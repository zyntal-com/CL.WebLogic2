using System.Net;
using System.Text;
using System.Text.RegularExpressions;
using CL.WebLogic.Content.Services;

namespace CL.WebLogic.Seo.Services;

/// <summary>
/// Turns a rendered page into Markdown for AI agents: the page's <c>&lt;main&gt;</c> (or its body) with headings,
/// paragraphs, links, emphasis, code, lists, quotes, tables and images. Navigation, headers, footers, forms, scripts,
/// styles, SVG, hidden elements and elements marked <c>data-llm-skip</c> are left out. Without an <c>&lt;h1&gt;</c>, the
/// page's <c>&lt;title&gt;</c> becomes one.
/// </summary>
public static partial class WebMarkdownConverter
{
    private static readonly HashSet<string> Skipped = new(StringComparer.OrdinalIgnoreCase)
    {
        "script", "style", "noscript", "template", "svg", "nav", "header", "footer", "form", "button", "select",
        "textarea", "iframe", "canvas", "aside", "dialog", "head", "object", "video", "audio"
    };

    private static readonly HashSet<string> Void = new(StringComparer.OrdinalIgnoreCase)
    {
        "area", "base", "br", "col", "embed", "hr", "img", "input", "link", "meta", "source", "track", "wbr"
    };

    private static readonly HashSet<string> Blocks = new(StringComparer.OrdinalIgnoreCase)
    {
        "p", "div", "section", "article", "main", "figure", "figcaption", "details", "summary", "dl", "dt", "dd", "address", "body"
    };

    /// <summary>Converts <paramref name="html"/> to Markdown.</summary>
    public static string Convert(string html)
    {
        ArgumentNullException.ThrowIfNull(html);
        var title = TitleElement().Match(html) is { Success: true } t ? Text(t.Groups[1].Value) : null;
        var scope = MainElement().Match(html) is { Success: true } main ? main.Groups[1].Value
            : BodyElement().Match(html) is { Success: true } body ? body.Groups[1].Value
            : html;

        var state = new State();
        foreach (Match token in Token().Matches(scope))
        {
            if (token.Groups["comment"].Success)
                continue;
            if (token.Groups["text"].Success)
            {
                if (state.SkipDepth == 0)
                    state.Text(token.Groups["text"].Value);
                continue;
            }

            var closing = token.Groups["close"].Value.Length > 0;
            var name = token.Groups["name"].Value.ToLowerInvariant();
            var attributes = token.Groups["attrs"].Value;
            var selfClosing = Void.Contains(name) || attributes.EndsWith('/');

            if (!closing)
            {
                var skip = state.SkipDepth > 0 || Skipped.Contains(name) || HiddenAttribute().IsMatch(attributes);
                if (!selfClosing)
                    state.Open.Push((name, skip));
                if (skip)
                {
                    if (!selfClosing)
                        state.SkipDepth++;
                    continue;
                }
                state.Start(name, attributes);
                if (selfClosing && !Void.Contains(name))
                    state.End(name);
            }
            else
            {
                // Close up to the matching open element (tolerates unclosed <p>/<li>).
                if (!state.Open.Any(o => o.Name == name))
                    continue;
                while (state.Open.TryPop(out var open))
                {
                    if (open.Skip)
                        state.SkipDepth--;
                    else
                        state.End(open.Name);
                    if (open.Name == name)
                        break;
                }
            }
        }

        var markdown = state.Finish();
        if (title is { Length: > 0 } && !markdown.StartsWith("# ", StringComparison.Ordinal) && !markdown.Contains("\n# ", StringComparison.Ordinal))
            markdown = "# " + WebMarkdownEscaper.Inline(title) + "\n\n" + markdown;
        return markdown.Length == 0 ? "" : markdown + "\n";
    }

    private static string Text(string html) => Whitespace().Replace(WebUtility.HtmlDecode(html), " ").Trim();

    private sealed class State
    {
        private readonly StringBuilder _out = new();
        private readonly Stack<(string Kind, int Number)> _lists = new();
        private readonly Stack<(int Start, string Href)> _links = new();
        private readonly Stack<int> _quotes = new();
        private readonly Stack<int> _codes = new();
        private readonly Stack<int> _pres = new();
        private int _pre;
        private bool _rowHasHeader;
        private int _rowCount;

        public Stack<(string Name, bool Skip)> Open { get; } = new();

        public int SkipDepth { get; set; }

        public void Text(string raw)
        {
            var text = WebUtility.HtmlDecode(raw);
            if (_pre > 0)
            {
                _out.Append(text);
                return;
            }
            text = Whitespace().Replace(text, " ");
            if (text == " " && (_out.Length == 0 || char.IsWhiteSpace(_out[^1])))
                return;
            if (_out.Length > 0 && char.IsWhiteSpace(_out[^1]))
                text = text.TrimStart();
            if (_codes.Count == 0)
            {
                // Page text stays text: no links, images, emphasis, raw HTML or list/heading markers from it.
                var lineStart = AtLineStart();
                text = WebMarkdownEscaper.Inline(text);
                if (lineStart)
                    text = WebMarkdownEscaper.LineStart(text);
            }
            _out.Append(text);
        }

        // True when nothing but indentation and list markers precede the text on the current line.
        private bool AtLineStart()
        {
            var lineStart = _out.Length;
            while (lineStart > 0 && _out[lineStart - 1] != '\n')
                lineStart--;
            return LinePrefix().IsMatch(_out.ToString(lineStart, _out.Length - lineStart));
        }

        public void Start(string name, string attributes)
        {
            switch (name)
            {
                case "h1" or "h2" or "h3" or "h4" or "h5" or "h6":
                    Block();
                    _out.Append('#', name[1] - '0').Append(' ');
                    break;
                case "br":
                    _out.Append(_pre > 0 ? "\n" : "  \n");
                    break;
                case "hr":
                    Block();
                    _out.Append("---");
                    Block();
                    break;
                case "strong" or "b":
                    _out.Append("**");
                    break;
                case "em" or "i":
                    _out.Append('_');
                    break;
                case "code" when _pre == 0:
                    _codes.Push(_out.Length);
                    break;
                case "pre":
                    Block();
                    _pres.Push(_out.Length);
                    _pre++;
                    break;
                case "a":
                    _links.Push((_out.Length, Attribute(attributes, "href") ?? ""));
                    break;
                case "img":
                    if (Attribute(attributes, "src") is { } src && Destination(src) is { } image)
                        _out.Append("![").Append(WebMarkdownEscaper.Inline(Whitespace().Replace(Attribute(attributes, "alt") ?? "", " "))).Append("](").Append(image).Append(')');
                    break;
                case "ul" or "ol":
                    if (_lists.Count == 0)
                        Block();
                    _lists.Push((name, 0));
                    break;
                case "li":
                    Line();
                    var indent = new string(' ', Math.Max(0, _lists.Count - 1) * 2);
                    if (_lists.TryPop(out var list))
                    {
                        _lists.Push((list.Kind, list.Number + 1));
                        _out.Append(indent).Append(list.Kind == "ol" ? (list.Number + 1) + ". " : "- ");
                    }
                    else
                        _out.Append("- ");
                    break;
                case "blockquote":
                    Block();
                    _quotes.Push(_out.Length);
                    break;
                case "table":
                    Block();
                    _rowCount = 0;
                    break;
                case "tr":
                    Line();
                    _out.Append('|');
                    _rowHasHeader = false;
                    break;
                case "th" or "td":
                    _rowHasHeader |= name == "th";
                    _out.Append(' ');
                    break;
                default:
                    if (Blocks.Contains(name))
                        Block();
                    break;
            }
        }

        public void End(string name)
        {
            switch (name)
            {
                case "h1" or "h2" or "h3" or "h4" or "h5" or "h6":
                    Block();
                    break;
                case "strong" or "b":
                    _out.Append("**");
                    break;
                case "em" or "i":
                    _out.Append('_');
                    break;
                case "code" when _pre == 0:
                    if (_codes.TryPop(out var codeStart))
                    {
                        var code = _out.ToString(codeStart, _out.Length - codeStart);
                        _out.Length = codeStart;
                        _out.Append(WebMarkdownEscaper.CodeSpan(code));
                    }
                    break;
                case "pre":
                    _pre = Math.Max(0, _pre - 1);
                    if (_pres.TryPop(out var preStart))
                    {
                        // A fence longer than any backtick run inside, so the block's text cannot close it.
                        var block = _out.ToString(preStart, _out.Length - preStart);
                        if (block.Length == 0 || block[^1] != '\n')
                            block += "\n";
                        var fence = WebMarkdownEscaper.CodeFence(block);
                        _out.Length = preStart;
                        _out.Append(fence).Append('\n').Append(block).Append(fence);
                    }
                    Block();
                    break;
                case "a":
                    if (_links.TryPop(out var link))
                    {
                        var label = _out.ToString(link.Start, _out.Length - link.Start).Trim();
                        _out.Length = link.Start;
                        _out.Append(link.Href.Length == 0 || link.Href.StartsWith('#') || Destination(link.Href) is not { } href || label.Length == 0
                            ? label
                            : "[" + Whitespace().Replace(label, " ") + "](" + href + ")"); // the text is escaped already
                    }
                    break;
                case "ul" or "ol":
                    _lists.TryPop(out _);
                    if (_lists.Count == 0)
                        Block();
                    break;
                case "blockquote":
                    if (_quotes.TryPop(out var start))
                    {
                        var quoted = _out.ToString(start, _out.Length - start).Trim('\n');
                        _out.Length = start;
                        _out.Append(string.Join('\n', quoted.Split('\n').Select(l => l.Length == 0 ? ">" : "> " + l)));
                    }
                    Block();
                    break;
                case "th" or "td":
                    while (_out.Length > 0 && _out[^1] == ' ')
                        _out.Length--;
                    _out.Append(" |");
                    break;
                case "tr":
                    if (_rowCount++ == 0 && _rowHasHeader)
                    {
                        var header = _out.ToString(_out.ToString().LastIndexOf('\n') + 1, _out.Length - (_out.ToString().LastIndexOf('\n') + 1));
                        var cells = header.Count(c => c == '|') - 1;
                        _out.Append('\n').Append('|').Append(string.Concat(Enumerable.Repeat(" --- |", Math.Max(1, cells))));
                    }
                    _out.Append('\n');
                    break;
                case "table":
                    Block();
                    break;
                default:
                    if (Blocks.Contains(name))
                        Block();
                    break;
            }
        }

        public string Finish()
        {
            var text = _out.ToString().Replace("\r", "", StringComparison.Ordinal);
            text = TrailingSpace().Replace(text, m => m.Value.StartsWith("  \n", StringComparison.Ordinal) ? "  \n" : "\n");
            return BlankLines().Replace(text, "\n\n").Trim();
        }

        private void Line()
        {
            if (_out.Length > 0 && _out[^1] != '\n')
                _out.Append('\n');
        }

        private void Block()
        {
            if (_out.Length == 0)
                return;
            Line();
            if (_out.Length > 1 && _out[^2] != '\n')
                _out.Append('\n');
        }
    }

    // A link target that cannot end the link early or run script: allowed schemes only (no javascript:, data:…),
    // and the characters that would close or break "(…)" escaped.
    private static string? Destination(string url)
    {
        var trimmed = url.Trim();
        if (!UrlSchemePolicy.Default.IsAllowed(trimmed))
            return null;
        var escaped = new StringBuilder(trimmed.Length);
        foreach (var c in trimmed)
        {
            _ = c switch
            {
                ' ' => escaped.Append("%20"),
                '(' => escaped.Append("%28"),
                ')' => escaped.Append("%29"),
                '<' => escaped.Append("%3C"),
                '>' => escaped.Append("%3E"),
                _ when char.IsControl(c) => escaped,
                _ => escaped.Append(c)
            };
        }
        return escaped.ToString();
    }

    private static string? Attribute(string attributes, string name)
    {
        foreach (Match m in AttributePattern().Matches(attributes))
        {
            if (string.Equals(m.Groups["name"].Value, name, StringComparison.OrdinalIgnoreCase))
                return WebUtility.HtmlDecode(m.Groups["dq"].Success ? m.Groups["dq"].Value : m.Groups["sq"].Success ? m.Groups["sq"].Value : m.Groups["bare"].Value);
        }
        return null;
    }

    [GeneratedRegex(@"<!--.*?-->(?<comment>)|<(?<close>/?)(?<name>[a-zA-Z][a-zA-Z0-9-]*)(?<attrs>(?:[^>""']|""[^""]*""|'[^']*')*)>|(?<text>[^<]+|<)", RegexOptions.Singleline, 1000)]
    private static partial Regex Token();

    [GeneratedRegex(@"(?<name>[^\s=/>]+)(?:\s*=\s*(?:""(?<dq>[^""]*)""|'(?<sq>[^']*)'|(?<bare>[^\s>]+)))?", RegexOptions.None, 1000)]
    private static partial Regex AttributePattern();

    [GeneratedRegex(@"(?:^|\s)(?:hidden|data-llm-skip)(?:[\s=/]|$)|aria-hidden\s*=\s*[""']?true", RegexOptions.IgnoreCase, 1000)]
    private static partial Regex HiddenAttribute();

    [GeneratedRegex(@"<title[^>]*>(.*?)</title\s*>", RegexOptions.Singleline | RegexOptions.IgnoreCase, 1000)]
    private static partial Regex TitleElement();

    [GeneratedRegex(@"<main\b[^>]*>(.*)</main\s*>", RegexOptions.Singleline | RegexOptions.IgnoreCase, 1000)]
    private static partial Regex MainElement();

    [GeneratedRegex(@"<body\b[^>]*>(.*)</body\s*>", RegexOptions.Singleline | RegexOptions.IgnoreCase, 1000)]
    private static partial Regex BodyElement();

    [GeneratedRegex(@"[ \t\r\n\f]+", RegexOptions.None, 1000)]
    private static partial Regex Whitespace();

    [GeneratedRegex(@"^[ ]*(?:(?:[-+]|\d{1,9}[.)])[ ]+)*$", RegexOptions.None, 1000)]
    private static partial Regex LinePrefix();

    [GeneratedRegex(@"[ \t]+\n", RegexOptions.None, 1000)]
    private static partial Regex TrailingSpace();

    [GeneratedRegex(@"\n{3,}", RegexOptions.None, 1000)]
    private static partial Regex BlankLines();
}
