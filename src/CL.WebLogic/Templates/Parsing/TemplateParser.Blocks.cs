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

    // Branches that end in different places are followed separately until they agree; this bounds the work.
    private const int MaxBranchPositions = 16;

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

        RejectFilter(source, $"{{foreach:{rest}}}", start);
        var selector = SelectorSyntax.TryParseSelector(source, IsAlias) ?? throw Error($"Unknown scope in {{foreach:{rest}}}.", start);
        if (alias is not null) _aliases.Add(alias);
        var aliasActive = alias is not null;
        Enter(start);
        try
        {
            // The body runs any number of times, so it must end where it starts; {empty} runs instead of it.
            var before = _html.Save();
            var body = ParseNodes(TemplateStopKind.Foreach, out var term, start);
            if (!_html.Matches(before))
                throw Error($"The {{foreach:{rest}}} body must end in the same markup context it starts in: close every tag, attribute and comment it opens.", start);
            // {empty} runs without an item: the alias's name there means what it means outside the loop.
            if (aliasActive)
            {
                _aliases.RemoveAt(_aliases.Count - 1);
                aliasActive = false;
            }
            IReadOnlyList<TemplateNode>? empty = null;
            if (term is not null && Eq(term, "empty"))
            {
                _html.Restore(before);
                empty = ParseNodes(TemplateStopKind.Foreach, out var after, start);
                if (after is not null && Eq(after, "empty"))
                    throw Error("{empty} is written twice in one {foreach}.", _pos - after.Length - 2);
                JoinBranches([before, _html.Save()], start);
            }
            return new ForeachNode(selector, string.IsNullOrEmpty(alias) ? null : alias, body, empty);
        }
        finally
        {
            _nesting--;
            if (aliasActive) _aliases.RemoveAt(_aliases.Count - 1);
        }
    }

    // A section is rendered where the layout's {rendersection} is (element text), not where it is defined: it starts
    // and ends in element text, and the markup around it continues as if it were not there.
    private void ParseSection(string name, int start)
    {
        Enter(start);
        var before = _html.Save();
        var body = ParseNodes(TemplateStopKind.Section, out _, start);
        _nesting--;
        if (TemplateContextRules.ValidateMarkupDirective(_html.InText, "/section") is { } error)
            throw Error($"Section '{name}' must end in element text: {error}", start);
        _html.Restore(before);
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
        var body = ParseNodes(TemplateStopKind.Block, out _, start);
        _blockDepth--;
        if (TemplateContextRules.ValidateMarkupDirective(_html.InText, "/block") is { } error)
            throw Error($"Block '{name}' must end in element text: {error}", start);
        return new BlockNode(name, body);
    }

    private ParentNode ParentInBlock(int start) =>
        _extends is not null && _blockDepth > 0
            ? ParentNode.Instance
            : throw Error("{parent} only works inside a {block} of a template that {extends} another.", start);

    private IfNode ParseIf(string rest, bool negate, int start)
    {
        RejectConditionMistake(rest, start);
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

    // Every branch is parsed from the position the {if} starts at; the markup after {/if} continues from all of
    // their ends (and from the start when there is no {else}).
    private IfNode ParseIfBranches(TemplateCondition condition, TemplateStopKind stop, int start)
    {
        var before = _html.Save();
        var ends = new List<HtmlContextTracker.Snapshot>();
        var branches = new List<ConditionalBranch> { new(condition, ParseBranch(stop, before, ends, out var term, start)) };
        IReadOnlyList<TemplateNode>? elseBody = null;

        while (term is not null && StartsWith(term, "elseif:"))
        {
            RejectConditionMistake(term.Substring(7), start);
            var next = SelectorSyntax.TryParseCondition(term.Substring(7), IsAlias) ?? throw Error($"Unknown scope in condition '{term}'.", start);
            branches.Add(new ConditionalBranch(next, ParseBranch(stop, before, ends, out term, start)));
        }

        if (term is not null && Eq(term, "else"))
        {
            elseBody = ParseBranch(stop, before, ends, out var after, start);
            if (after is not null && !after.StartsWith('/'))
                throw Error($"{{{after}}} can't follow {{else}}: {{else}} is the last branch of {TagAt(start)} on line {LineOf(start)}.", _pos - after.Length - 2);
        }
        else
            ends.Add(before);

        JoinBranches(ends, start);
        return new IfNode(branches, elseBody);
    }

    private List<TemplateNode> ParseBranch(TemplateStopKind stop, HtmlContextTracker.Snapshot before, List<HtmlContextTracker.Snapshot> ends, out string? term, int openedAt)
    {
        _html.Restore(before);
        var nodes = ParseNodes(stop, out term, openedAt);
        ends.Add(_html.Save());
        return nodes;
    }

    private void JoinBranches(IEnumerable<HtmlContextTracker.Snapshot> ends, int start)
    {
        _html.Join(ends);
        if (_html.Positions > MaxBranchPositions)
            throw Error($"Branches leave the markup in more than {MaxBranchPositions} different places; make each branch open and close the same markup.", start);
    }

    private SwitchNode ParseSwitch(string rest, int start)
    {
        RejectFilter(rest, $"{{switch:{rest}}}", start);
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

    // Like {if}: each case is parsed from the position the {switch} starts at. Text between the cases is never
    // written, so it does not move the position either.
    private SwitchNode ParseSwitchBody(TemplateSelector subject, int start)
    {
        var cases = new List<SwitchCase>();
        IReadOnlyList<TemplateNode>? defaultBody = null;
        var before = _html.Save();
        var ends = new List<HtmlContextTracker.Snapshot>();

        ParseNodes(TemplateStopKind.SwitchBody, out var term, start);
        while (term is not null && !Eq(term, "/switch"))
        {
            var isCase = StartsWith(term, "case:");
            if (!isCase && !Eq(term, "default"))
                throw Error($"Unexpected {{{term}}} in switch.", start);
            if (!isCase && defaultBody is not null)
                throw Error($"{{default}} is written twice in {TagAt(start)} on line {LineOf(start)}.", _pos - term.Length - 2);

            var value = isCase ? term.Substring(5).Trim().Trim('"', '\'') : null;
            var body = ParseBranch(isCase ? TemplateStopKind.CaseBody : TemplateStopKind.DefaultBody, before, ends, out var t, start);
            if (isCase) cases.Add(new SwitchCase(value!, body));
            else defaultBody = body;

            _html.Restore(before);
            if (t is not null && (Eq(t, "/case") || Eq(t, "/default")))
                ParseNodes(TemplateStopKind.SwitchBody, out term, start);
            else
                term = t;
        }

        if (defaultBody is null)
            ends.Add(before);
        JoinBranches(ends, start);
        return new SwitchNode(subject, cases, defaultBody);
    }

    private PartialNode ParsePartial(string rest, int start)
    {
        var (path, attributes) = TemplateAttributeSyntax.SplitFirstToken(rest);
        var arguments = new List<PartialArgument>();
        foreach (var (name, value, quoted) in TemplateAttributeSyntax.Parse(attributes))
        {
            if (quoted)
                RejectQuotedToken(name, value, start);
            else
                RejectFilter(value, $"partial argument '{name}'", start);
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
