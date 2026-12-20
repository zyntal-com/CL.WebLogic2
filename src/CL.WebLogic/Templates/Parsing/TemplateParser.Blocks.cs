using CL.WebLogic.Templates.Ast;
using CL.WebLogic.Templates.Escaping;
using static CL.WebLogic.Templates.Parsing.TemplateMarkers;

namespace CL.WebLogic.Templates.Parsing;

// Block directives: foreach, section, if/elseif/else, switch, partial and widget.
public sealed partial class TemplateParser
{
    // Words that already mean something before a ':' inside {…}. A foreach alias with one of these names is shadowed
    // ({t:label} prints the text key "label") or opens a block ({section:x}), so it is refused up front.
    private static readonly HashSet<string> ReservedAliases = new(StringComparer.OrdinalIgnoreCase)
    {
        "section", "rendersection", "foreach", "if", "ifnot", "elseif", "switch", "case", "widgetarea", "form", "widget",
        "partial", "asset", "t", "raw", "model", "page", "query", "route", "item", "param", "loop", "user", "block", "extends", "theme"
    };

    // Each level costs a few stack frames: a crafted theme nesting thousands deep would overflow the stack.
    private const int MaxNesting = 64;

    private void Enter(int start, bool block = false)
    {
        if (!block)
            _nesting++;
        if (_nesting + _blockDepth > MaxNesting)
            throw Error($"Blocks are nested more than {MaxNesting} deep.", start);
    }

    private ForeachNode ParseForeach(string rest, int start)
    {
        var source = rest.Trim();
        string? alias = null;
        var asIndex = source.IndexOf(" as ", StringComparison.OrdinalIgnoreCase);
        if (asIndex >= 0)
        {
            alias = source.Substring(asIndex + 4).Trim();
            source = source.Substring(0, asIndex).Trim();
            if (ReservedAliases.Contains(alias))
                throw Error($"'{alias}' can't be a foreach alias in {{foreach:{rest}}}: {{{alias}:…}} already means something in templates. Pick another name.", start);
        }

        var selector = SelectorSyntax.TryParseSelector(source, IsAlias) ?? throw Error($"Unknown scope in {{foreach:{rest}}}.", start);
        if (alias is not null) _aliases.Add(alias);
        Enter(start);
        try
        {
            var body = ParseNodes(TemplateStopKind.Foreach, out var term);
            IReadOnlyList<TemplateNode>? empty = null;
            if (term is not null && Eq(term, "empty"))
                empty = ParseNodes(TemplateStopKind.Foreach, out _);
            return new ForeachNode(selector, string.IsNullOrEmpty(alias) ? null : alias, body, empty);
        }
        finally
        {
            _nesting--;
            if (alias is not null) _aliases.RemoveAt(_aliases.Count - 1);
        }
    }

    private void ParseSection(string name)
    {
        Enter(_pos);
        var body = ParseNodes(TemplateStopKind.Section, out _);
        _nesting--;
        _sections.Add(new SectionDefinition(name, body));
    }

    // Blocks sit at the top level or inside other blocks, in element text, and end in element text: a replacing
    // block is parsed in that context, so the parent's context must match.
    private BlockNode ParseBlock(string name, int start)
    {
        if (name.Length == 0 || !char.IsAsciiLetter(name[0]) || !name.All(c => char.IsAsciiLetterOrDigit(c) || c is '-' or '_' or '.'))
            throw Error($"Block name '{name}' must start with a letter and use only letters, digits, '-', '_' and '.'.", start);
        if (_nesting > 0)
            throw Error($"{{block:{name}}} must be at the top level or inside another {{block}}, not inside foreach, if, switch or section.", start);
        if (!_blockNames.Add(name))
            throw Error($"Block '{name}' is defined twice.", start);

        _blockDepth++;
        Enter(start, block: true);
        var body = ParseNodes(TemplateStopKind.Block, out _);
        _blockDepth--;
        if (TemplateContextRules.ValidateMarkupDirective(_html.Current, "/block") is { } error)
            throw Error($"Block '{name}' must end in element text: {error}", start);
        return new BlockNode(name, body);
    }

    private ParentNode ParentInBlock(int start) =>
        _extends is not null && _blockDepth > 0
            ? ParentNode.Instance
            : throw Error("{parent} only works inside a {block} of a template that {extends} another.", start);

    private IfNode ParseIf(string rest, bool negate, int start)
    {
        var condition = SelectorSyntax.TryParseCondition(rest, IsAlias) ?? throw Error($"Unknown scope in condition '{rest}'.", start);
        if (negate) condition = new NotCondition(condition);

        var stop = negate ? TemplateStopKind.IfNotBody : TemplateStopKind.IfBody;
        Enter(start);
        try
        {
            return ParseIfBranches(condition, stop, start);
        }
        finally
        {
            _nesting--;
        }
    }

    private IfNode ParseIfBranches(TemplateCondition condition, TemplateStopKind stop, int start)
    {
        var branches = new List<ConditionalBranch> { new(condition, ParseNodes(stop, out var term)) };
        IReadOnlyList<TemplateNode>? elseBody = null;

        while (term is not null && StartsWith(term, "elseif:"))
        {
            var next = SelectorSyntax.TryParseCondition(term.Substring(7), IsAlias) ?? throw Error($"Unknown scope in condition '{term}'.", start);
            branches.Add(new ConditionalBranch(next, ParseNodes(stop, out term)));
        }

        if (term is not null && Eq(term, "else"))
            elseBody = ParseNodes(stop, out _);

        return new IfNode(branches, elseBody);
    }

    private SwitchNode ParseSwitch(string rest, int start)
    {
        var subject = SelectorSyntax.TryParseSelector(rest.Trim(), IsAlias) ?? throw Error($"Unknown scope in {{switch:{rest}}}.", start);
        Enter(start);
        try
        {
            return ParseSwitchBody(subject, start);
        }
        finally
        {
            _nesting--;
        }
    }

    private SwitchNode ParseSwitchBody(TemplateSelector subject, int start)
    {
        var cases = new List<SwitchCase>();
        IReadOnlyList<TemplateNode>? defaultBody = null;

        ParseNodes(TemplateStopKind.SwitchBody, out var term);
        while (term is not null && !Eq(term, "/switch"))
        {
            var isCase = StartsWith(term, "case:");
            if (!isCase && !Eq(term, "default"))
                throw Error($"Unexpected {{{term}}} in switch.", start);

            var value = isCase ? term.Substring(5).Trim().Trim('"', '\'') : null;
            var body = ParseNodes(isCase ? TemplateStopKind.CaseBody : TemplateStopKind.DefaultBody, out var t);
            if (isCase) cases.Add(new SwitchCase(value!, body));
            else defaultBody = body;

            if (t is not null && (Eq(t, "/case") || Eq(t, "/default")))
                ParseNodes(TemplateStopKind.SwitchBody, out term);
            else
                term = t;
        }

        return new SwitchNode(subject, cases, defaultBody);
    }

    private PartialNode ParsePartial(string rest, int start)
    {
        var (path, attributes) = TemplateAttributeSyntax.SplitFirstToken(rest);
        var arguments = new List<PartialArgument>();
        foreach (var (name, value, quoted) in TemplateAttributeSyntax.Parse(attributes))
        {
            arguments.Add(quoted
                ? PartialArgument.FromLiteral(name, value)
                : PartialArgument.FromSelector(name, SelectorSyntax.TryParseSelector(value, IsAlias)
                    ?? throw Error($"Unknown scope in partial argument '{name}'.", start)));
        }
        return new PartialNode(path, arguments);
    }

    private WidgetNode ParseWidget(string rest, int start)
    {
        var (name, attributes) = TemplateAttributeSyntax.SplitFirstToken(rest);
        var parsed = new List<WidgetArgument>();
        foreach (var (attrName, value, _) in TemplateAttributeSyntax.Parse(attributes))
            parsed.Add(new WidgetArgument(attrName, ParseInlineValue(value, start)));
        return new WidgetNode(name, parsed);
    }

    private FormNode ParseForm(string rest, int start)
    {
        var widget = ParseWidget(rest, start);
        return new FormNode(widget.Name, widget.Attributes);
    }

    /// <summary>Widget attribute values are data, not markup: literals plus plain (unencoded) tokens.</summary>
    private List<TemplateNode> ParseInlineValue(string value, int start)
    {
        var nodes = new List<TemplateNode>();
        var i = 0;
        while (i < value.Length)
        {
            var open = value.IndexOf('{', i);
            var close = open < 0 ? -1 : value.IndexOf('}', open + 1);
            if (open < 0 || close < 0)
            {
                nodes.Add(new LiteralNode(value.Substring(i)));
                break;
            }

            if (open > i) nodes.Add(new LiteralNode(value.Substring(i, open - i)));
            var (selectorText, filters) = SelectorSyntax.ParseExpression(value.Substring(open + 1, close - open - 1));
            var selector = SelectorSyntax.TryParseSelector(selectorText, IsAlias) ?? throw Error($"Unknown scope in widget attribute '{value}'.", start);
            nodes.Add(new TokenNode(selector, filters, raw: false, TemplateEncodingContext.Plain));
            i = close + 1;
        }
        return nodes;
    }
}
