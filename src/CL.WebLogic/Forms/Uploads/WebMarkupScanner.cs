using System.Collections.Frozen;
using System.Text;

namespace CL.WebLogic.Forms.Uploads;

/// <summary>
/// Finds markup a browser could run in the first bytes of an upload: text that starts with a tag, or active
/// markup anywhere (script, svg, html, iframe, ... tags, a doctype or XML declaration, an <c>on…=</c> event
/// handler or a <c>javascript:</c> URL inside a tag). Byte order marks are skipped; UTF-16 (with a BOM) is
/// decoded; anything else is read byte by byte, which finds the ASCII tokens in UTF-8 and single-byte encodings.
/// </summary>
internal static class WebMarkupScanner
{
    private const int MaxTagScan = 2048;

    private static readonly FrozenSet<string> ActiveTags = FrozenSet.Create(StringComparer.OrdinalIgnoreCase,
    [
        "script", "svg", "html", "head", "body", "iframe", "frame", "frameset", "object", "embed", "applet", "meta", "link",
        "base", "style", "form", "img", "image", "math", "xml", "xsl", "video", "audio", "source", "input", "button",
        "details", "marquee", "template", "foreignobject", "animate", "set", "use", "portal", "noscript", "isindex"
    ]);

    /// <summary>True when <paramref name="bytes"/> start like markup or contain active markup.</summary>
    public static bool IsMarkup(ReadOnlySpan<byte> bytes)
    {
        var text = Decode(bytes);
        return StartsWithTag(text) || ContainsActiveMarkup(text);
    }

    /// <summary>True for text with a UTF-16 byte order mark.</summary>
    public static bool IsUtf16(ReadOnlySpan<byte> bytes) =>
        bytes.Length >= 2 && ((bytes[0] == 0xFF && bytes[1] == 0xFE) || (bytes[0] == 0xFE && bytes[1] == 0xFF));

    private static string Decode(ReadOnlySpan<byte> bytes)
    {
        if (bytes.Length >= 2 && bytes[0] == 0xFF && bytes[1] == 0xFE)
            return Encoding.Unicode.GetString(bytes[2..(2 + ((bytes.Length - 2) & ~1))]);
        if (bytes.Length >= 2 && bytes[0] == 0xFE && bytes[1] == 0xFF)
            return Encoding.BigEndianUnicode.GetString(bytes[2..(2 + ((bytes.Length - 2) & ~1))]);
        if (bytes.StartsWith((ReadOnlySpan<byte>)[0xEF, 0xBB, 0xBF]))
            bytes = bytes[3..];
        return Encoding.Latin1.GetString(bytes);
    }

    private static bool StartsWithTag(string text)
    {
        var start = 0;
        while (start < text.Length && text[start] is ' ' or '\t' or '\r' or '\n' or '\f' or '\uFEFF')
            start++;
        return start < text.Length && text[start] == '<';
    }

    private static bool ContainsActiveMarkup(string text)
    {
        for (var open = text.IndexOf('<', StringComparison.Ordinal); open >= 0 && open < text.Length - 1; open = text.IndexOf('<', open + 1))
        {
            var rest = text.AsSpan(open + 1);
            if (rest.StartsWith("!doctype", StringComparison.OrdinalIgnoreCase) || rest.StartsWith("?xml", StringComparison.OrdinalIgnoreCase))
                return true;
            var length = 0;
            while (length < rest.Length && length < 64 && (char.IsAsciiLetterOrDigit(rest[length]) || rest[length] is ':' or '-' or '_'))
                length++;
            if (length == 0 || !char.IsAsciiLetter(rest[0]))
                continue;
            var name = rest[..length];
            var colon = name.LastIndexOf(':');
            if (ActiveTags.GetAlternateLookup<ReadOnlySpan<char>>().Contains(colon < 0 ? name : name[(colon + 1)..]))
                return true;
            if (HasActiveAttribute(rest[length..]))
                return true;
        }
        return false;
    }

    /// <summary>An <c>on…=</c> handler or a <c>javascript:</c> URL before the tag closes.</summary>
    private static bool HasActiveAttribute(ReadOnlySpan<char> tag)
    {
        var end = tag[..Math.Min(tag.Length, MaxTagScan)].IndexOf('>');
        var body = end < 0 ? tag[..Math.Min(tag.Length, MaxTagScan)] : tag[..end];
        if (body.Contains("javascript:", StringComparison.OrdinalIgnoreCase))
            return true;
        for (var i = 1; i + 2 < body.Length; i++)
        {
            if (body[i - 1] is not (' ' or '\t' or '\r' or '\n' or '/' or '"' or '\'') || char.ToLowerInvariant(body[i]) != 'o' || char.ToLowerInvariant(body[i + 1]) != 'n')
                continue;
            var j = i + 2;
            while (j < body.Length && char.IsAsciiLetter(body[j]))
                j++;
            if (j == i + 2)
                continue;
            while (j < body.Length && body[j] is ' ' or '\t' or '\r' or '\n')
                j++;
            if (j < body.Length && body[j] == '=')
                return true;
        }
        return false;
    }
}
