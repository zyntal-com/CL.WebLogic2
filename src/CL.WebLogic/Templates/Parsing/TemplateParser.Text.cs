using CL.WebLogic.Templates.Ast;
using CL.WebLogic.Templates.Escaping;

namespace CL.WebLogic.Templates.Parsing;

// Literal text: feeding the context tracker, automatic nonces, verbatim blocks and finding directive ends.
public sealed partial class TemplateParser
{
    private static readonly string[] RawTextTags = ["script", "style"];

    // A directive longer than this stays literal text. Real directives are short; without a cap every '{' on a
    // long line would scan to the end of the line, which makes parsing quadratic.
    private const int MaxDirectiveLength = 512;

    /// <summary>
    /// The context a value at the current position lands in. When earlier {if}/{switch} branches left the
    /// markup in positions that would encode it differently, that is a parse error.
    /// </summary>
    private TemplateEncodingContext ContextAt(int position) =>
        _html.Ambiguous
            ? throw Error("The branches of an earlier {if} or {switch} leave the markup in different places (for example one opens an attribute or tag the other does not), so this value's encoding is unclear. Make every branch open and close the same markup.", position)
            : _html.Current;

    /// <summary>
    /// Adds literal text, inserting a nonce attribute into static <c>&lt;script&gt;</c> and
    /// <c>&lt;style&gt;</c> tags (in element text) that do not already carry one.
    /// </summary>
    private void EmitLiteral(string text, int absoluteStart, List<TemplateNode> nodes)
    {
        var fed = 0;
        var emitted = 0;
        for (var i = text.IndexOf('<'); i >= 0; i = text.IndexOf('<', i + 1))
        {
            var nameEnd = MatchRawTextTag(text, i);
            if (nameEnd < 0)
                continue;

            _html.Feed(text.Substring(fed, i - fed));
            fed = i;
            if (!_html.InText || SourceTagHasNonce(absoluteStart + nameEnd))
                continue;

            nodes.Add(new LiteralNode(text.Substring(emitted, nameEnd - emitted)));
            nodes.Add(new KeywordNode(TemplateKeyword.NonceAttribute));
            emitted = nameEnd;
        }

        _html.Feed(text.Substring(fed));
        if (emitted < text.Length)
            nodes.Add(new LiteralNode(text.Substring(emitted)));
    }

    /// <summary>Index just after <c>&lt;script</c> / <c>&lt;style</c> at <paramref name="index"/>, or -1.</summary>
    private static int MatchRawTextTag(string text, int index)
    {
        foreach (var name in RawTextTags)
        {
            var end = index + 1 + name.Length;
            if (end < text.Length
                && string.Compare(text, index + 1, name, 0, name.Length, StringComparison.OrdinalIgnoreCase) == 0
                && (char.IsWhiteSpace(text[end]) || text[end] is '>' or '/'))
                return end;
        }
        return -1;
    }

    /// <summary>True when the tag starting before <paramref name="position"/> already has a nonce (or never closes).</summary>
    private bool SourceTagHasNonce(int position)
    {
        var close = _src.IndexOf('>', position);
        return close < 0 || _src.IndexOf("nonce", position, close - position, StringComparison.OrdinalIgnoreCase) >= 0;
    }

    private VerbatimNode ReadVerbatim(int start)
    {
        const string closeTag = "{/verbatim}";
        var index = _src.IndexOf(closeTag, _pos, StringComparison.OrdinalIgnoreCase);
        if (index < 0)
            throw Error("Missing {/verbatim}.", start);

        var text = _src.Substring(_pos, index - _pos);
        _html.Feed(text);
        _pos = index + closeTag.Length;
        return new VerbatimNode(text);
    }

    /// <summary>Index of the <c>}</c> matching the <c>{</c> at <paramref name="open"/> (nested braces allowed), or -1.</summary>
    private int FindDirectiveEnd(int open)
    {
        var depth = 0;
        var limit = Math.Min(_src.Length, open + 1 + MaxDirectiveLength);
        for (var i = open + 1; i < limit; i++)
        {
            switch (_src[i])
            {
                case '{':
                    depth++;
                    break;
                case '}' when depth == 0:
                    return i;
                case '}':
                    depth--;
                    break;
                case '\n' when depth == 0:
                    return -1; // directives never span lines; this keeps multi-line JS/CSS blocks literal
            }
        }
        return -1;
    }

}
