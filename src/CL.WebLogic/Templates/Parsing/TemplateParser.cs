using System.Text;
using CL.WebLogic.Templates.Ast;
using CL.WebLogic.Templates.Escaping;
using static CL.WebLogic.Templates.Parsing.TemplateMarkers;

namespace CL.WebLogic.Templates.Parsing;

/// <summary>
/// Recursive-descent parser turning template text into a <see cref="TemplateDocument"/>.
/// <para>
/// A <c>{</c> only starts a directive when a known keyword, scope or active loop alias follows
/// it immediately — anything else is literal text, so inline CSS / JS braces need no escaping.
/// Every value token records the markup context it appears in (see <see cref="HtmlContextTracker"/>);
/// values in unsafe positions are rejected with a <see cref="TemplateParseException"/>.
/// </para>
/// </summary>
public sealed partial class TemplateParser
{
    private readonly string _src;
    private readonly string? _path;
    private readonly HtmlContextTracker _html = new();
    private readonly List<SectionDefinition> _sections = [];
    private readonly List<string> _aliases = [];
    private readonly HashSet<string> _blockNames = new(StringComparer.OrdinalIgnoreCase);
    private string? _extends;
    private int _blockDepth;
    private int _nesting; // open foreach/if/switch/section blocks: {block} may not sit inside them
    private int _pos;

    private TemplateParser(string source, string? path)
    {
        _src = source ?? string.Empty;
        _path = path;
    }

    /// <summary>Parses a full template (honouring a leading <c>{layout:…}</c>).</summary>
    public static TemplateDocument Parse(string source, string? templatePath = null) =>
        new TemplateParser(source, templatePath).ParseDocument();

    private TemplateDocument ParseDocument()
    {
        var layout = TryConsumeLeading("{layout:");
        _extends = layout is null ? TryConsumeLeading("{extends:") : null;
        if (_extends is not null && TryConsumeLeading("{layout:") is not null)
            throw Error("A template that {extends} another takes its layout from it; remove {layout}.", 0);
        if (_extends is { Length: 0 })
            throw Error("{extends:} needs a template path.", 0);
        var nodes = ParseNodes(TemplateStopKind.Document, out _);
        if (_extends is not null)
        {
            foreach (var node in nodes)
            {
                if (node is BlockNode || node is LiteralNode literal && string.IsNullOrWhiteSpace(literal.Text))
                    continue;
                throw Error("A template that {extends} another may only contain {block} and {section} definitions at the top level.", 0);
            }
            nodes = [.. nodes.OfType<BlockNode>()];
        }
        return new TemplateDocument(layout, nodes, _sections, _extends);
    }

    private string? TryConsumeLeading(string directive)
    {
        var i = _pos;
        while (i < _src.Length && char.IsWhiteSpace(_src[i])) i++;
        if (i + directive.Length > _src.Length || string.Compare(_src, i, directive, 0, directive.Length, StringComparison.OrdinalIgnoreCase) != 0)
            return null;

        var close = _src.IndexOf('}', i);
        if (close < 0)
            return null;

        var value = _src.Substring(i + directive.Length, close - i - directive.Length).Trim();
        var j = close + 1;
        while (j < _src.Length && char.IsWhiteSpace(_src[j])) j++;
        _pos = j;
        return value;
    }

    private List<TemplateNode> ParseNodes(TemplateStopKind stop, out string? terminator, int openedAt = -1)
    {
        terminator = null;
        var nodes = new List<TemplateNode>();
        var literal = new StringBuilder();

        void Flush()
        {
            if (literal.Length == 0) return;
            var text = literal.ToString();
            EmitLiteral(text, _pos - text.Length, nodes);
            literal.Clear();
        }

        while (_pos < _src.Length)
        {
            var c = _src[_pos];
            if (c == '{' && TryReadLegacyToken(Flush, out var legacy, out var afterLegacy))
            {
                nodes.Add(legacy);
                _pos = afterLegacy;
                continue;
            }

            var close = c == '{' ? FindDirectiveEnd(_pos) : -1;
            if (close < 0)
            {
                if (c == '{')
                    RejectUnfinishedDirective(Flush);
                literal.Append(c);
                _pos++;
                continue;
            }

            var start = _pos;
            var body = _src.Substring(_pos + 1, close - _pos - 1);
            var end = close + 1;

            if (IsMarker(body))
            {
                if (!IsStop(stop, body))
                    throw Error(UnexpectedMarker(body, stop, openedAt), start);
                Flush();
                terminator = body;
                _pos = end;
                return nodes;
            }

            RejectMistake(body, start, stop, Flush);

            var node = TryParseDirective(body, start, end, Flush);
            if (node is null)
            {
                // Not a directive: emit "{" and rescan from the next character.
                literal.Append(c);
                _pos++;
                continue;
            }

            if (node is not SectionPlaceholder)
                nodes.Add(node);
        }

        if (stop != TemplateStopKind.Document)
            throw Error($"Missing {Closer(stop)}: {TagAt(openedAt)} on line {LineOf(openedAt)} is never closed.{LookalikeHint()}", openedAt);

        Flush();
        return nodes;
    }

    /// <summary>Parses the directive at <paramref name="start"/>; returns null when it is not one.</summary>
    private TemplateNode? TryParseDirective(string body, int start, int end, Action flush)
    {
        if (Eq(body, "renderbody")) return Keyword(new KeywordNode(TemplateKeyword.RenderBody), "renderbody");
        if (Eq(body, "renderhead")) return Keyword(new KeywordNode(TemplateKeyword.RenderHead), "renderhead");
        if (Eq(body, "theme_css")) return Keyword(new KeywordNode(TemplateKeyword.ThemeCss), "theme_css");
        if (Eq(body, "ui_kit")) return Keyword(new KeywordNode(TemplateKeyword.UiKit), "ui_kit");
        if (Eq(body, "weblogic_scripts")) return Keyword(new KeywordNode(TemplateKeyword.WebLogicScripts), "weblogic_scripts");
        if (Eq(body, "nonce")) { flush(); _pos = end; return Checked(new KeywordNode(TemplateKeyword.Nonce), TemplateContextRules.ValidateTextDirective(ContextAt(start), "nonce")); }
        if (Eq(body, "csrf")) return Keyword(new CsrfNode(CsrfKind.Field), "csrf");
        if (Eq(body, "csrf_meta")) return Keyword(new CsrfNode(CsrfKind.Meta), "csrf_meta");
        if (Eq(body, "csrf_token")) { flush(); _pos = end; return Checked(new CsrfNode(CsrfKind.Token), TemplateContextRules.ValidateTextDirective(ContextAt(start), "csrf_token")); }
        if (Eq(body, "verbatim")) { flush(); _pos = end; return ReadVerbatim(start); }

        if (Eq(body, "parent")) return Keyword(ParentInBlock(start), "parent");
        if (TryRest(body, "block:", out var block)) { Keyword(SectionPlaceholder.Instance, "block"); return ParseBlock(block.Trim(), start); }
        if (TryRest(body, "section:", out var section)) { Keyword(SectionPlaceholder.Instance, "section"); ParseSection(section.Trim(), start); return SectionPlaceholder.Instance; }
        if (TryRest(body, "rendersection:", out var rendersection)) return Keyword(new RenderSectionNode(rendersection.Trim()), "rendersection");
        if (TryRest(body, "foreach:", out var foreachRest)) { flush(); _pos = end; return ParseForeach(foreachRest, start); }
        if (TryRest(body, "ifnot:", out var ifnot)) { flush(); _pos = end; return ParseIf(ifnot, negate: true, start); }
        if (TryRest(body, "if:", out var ifRest)) { flush(); _pos = end; return ParseIf(ifRest, negate: false, start); }
        if (TryRest(body, "switch:", out var switchRest)) { flush(); _pos = end; return ParseSwitch(switchRest, start); }
        if (TryRest(body, "widgetarea:", out var area)) return Keyword(new WidgetAreaNode(area.Trim()), "widgetarea");
        if (TryRest(body, "form:", out var form)) return Keyword(ParseForm(form, start), "form");
        if (TryRest(body, "widget:", out var widget)) return Keyword(ParseWidget(widget, start), "widget");
        if (TryRest(body, "partial:", out var partial)) return Keyword(ParsePartial(partial, start), "partial");
        if (TryRest(body, "asset:", out var asset)) { flush(); _pos = end; var at = ContextAt(start); return Checked(new AssetNode(asset.Trim(), at), TemplateContextRules.ValidateTextDirective(at, "asset")); }
        if (TryRest(body, "t:", out var text)) { flush(); _pos = end; var at = ContextAt(start); return Checked(new TextNode(text.Trim(), at), TemplateContextRules.ValidateTextDirective(at, "t")); }
        if (TryRest(body, "raw:", out var raw)) { flush(); _pos = end; return MakeToken(raw, raw: true, start) ?? throw Error($"Unknown scope in {{raw:{raw}}}.", start); }

        if (TryMakeBareItemToken(body, start, flush) is { } bare)
        {
            _pos = end;
            return bare;
        }

        if (!LooksLikeToken(body))
            return null;

        flush();
        var token = MakeToken(body, raw: false, start);
        if (token is null)
            return null; // unknown scope word (e.g. inline CSS "{color:red}") stays literal
        _pos = end;
        return token;

        TemplateNode Keyword(TemplateNode node, string name)
        {
            flush();
            _pos = end;
            return Checked(node, TemplateContextRules.ValidateMarkupDirective(_html.InText, name));
        }

        TemplateNode Checked(TemplateNode node, string? error) => error is null ? node : throw Error(error, start);
    }

    /// <summary>
    /// v1 <c>{{dotted.path}}</c> token: <c>page.x</c> and <c>item.x</c> read those scopes, anything
    /// else reads the model (then globals). Encoded for its context like any other token.
    /// </summary>
    private bool TryReadLegacyToken(Action flush, out TokenNode token, out int after)
    {
        token = null!;
        after = _pos;
        if (_pos + 1 >= _src.Length || _src[_pos + 1] != '{')
            return false;

        var i = _pos + 2;
        var start = i;
        while (i < _src.Length && (char.IsAsciiLetterOrDigit(_src[i]) || _src[i] is '_' or '.' or '-')) i++;
        if (i == start || i + 1 >= _src.Length || _src[i] != '}' || _src[i + 1] != '}')
            return false;

        var dotted = _src.Substring(start, i - start);
        var selector = StartsWith(dotted, "page.") ? new TemplateSelector(TemplateScope.Page, dotted.Substring(5))
            : StartsWith(dotted, "item.") ? new TemplateSelector(TemplateScope.Item, dotted.Substring(5))
            : new TemplateSelector(TemplateScope.None, dotted);

        flush(); // the preceding literal decides the context
        var context = ContextAt(_pos);
        var error = TemplateContextRules.ValidateToken(context, [], raw: false, _html.InScriptString, _html.InScriptTemplateLiteral);
        if (error is not null)
            throw Error(error, _pos);

        token = new TokenNode(selector, [], raw: false, context);
        after = i + 2;
        return true;
    }

    /// <summary><c>{item}</c> or <c>{alias}</c> (optionally with filters): the current loop item itself.</summary>
    private TokenNode? TryMakeBareItemToken(string body, int start, Action flush)
    {
        var (selectorText, filters) = SelectorSyntax.ParseExpression(body);
        TemplateSelector? selector = null;
        if (Eq(selectorText, "item"))
            selector = new TemplateSelector(TemplateScope.Item, string.Empty);
        else if (selectorText.Length > 0 && IsAlias(selectorText))
            selector = new TemplateSelector(TemplateScope.Alias, string.Empty, selectorText);

        if (selector is null)
            return null;

        flush(); // feed the preceding literal first: the context must be the one the value lands in
        var context = ContextAt(start);
        var error = TemplateContextRules.ValidateToken(context, filters, raw: false, _html.InScriptString, _html.InScriptTemplateLiteral);
        return error is null ? new TokenNode(selector, filters, raw: false, context) : throw Error(error, start);
    }

    private TokenNode? MakeToken(string expression, bool raw, int start)
    {
        var (selectorText, filters) = SelectorSyntax.ParseExpression(expression.Trim());
        var selector = SelectorSyntax.TryParseSelector(selectorText, IsAlias);
        if (selector is null)
            return null;

        // {raw:…} is written as-is wherever it lands, so earlier branches may disagree about the position.
        var context = raw ? _html.Current : ContextAt(start);
        var error = TemplateContextRules.ValidateToken(context, filters, raw, _html.InScriptString, _html.InScriptTemplateLiteral);
        if (error is not null)
            throw Error(error, start);

        return new TokenNode(selector, filters, raw, context);
    }

    private bool IsAlias(string word) => _aliases.Contains(word, StringComparer.OrdinalIgnoreCase);

    private static bool LooksLikeToken(string body)
    {
        var colon = body.IndexOf(':');
        if (colon <= 0 || colon == body.Length - 1)
            return false;
        for (var i = 0; i < colon; i++)
        {
            if (!char.IsAsciiLetter(body[i]) && body[i] != '_')
                return false;
        }
        return true;
    }

    private static bool TryRest(string body, string prefix, out string rest)
    {
        if (StartsWith(body, prefix))
        {
            rest = body.Substring(prefix.Length);
            return true;
        }

        rest = string.Empty;
        return false;
    }

    private TemplateParseException Error(string message, int position)
    {
        var line = 1;
        var column = 1;
        for (var i = 0; i < position && i < _src.Length; i++)
        {
            if (_src[i] == '\n') { line++; column = 1; }
            else column++;
        }
        return new TemplateParseException(message, line, column, _path);
    }

    /// <summary>Marker returned for <c>{section}</c> blocks, which are collected rather than emitted.</summary>
    private sealed class SectionPlaceholder : TemplateNode
    {
        public static readonly SectionPlaceholder Instance = new();
    }
}
