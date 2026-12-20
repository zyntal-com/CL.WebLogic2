using System.Text;
using System.Text.Encodings.Web;
using System.Text.Unicode;
using CL.WebLogic.Content.Services;

namespace CL.WebLogic.Templates.Escaping;

/// <summary>Encodes text for a <see cref="TemplateEncodingContext"/>.</summary>
public static class TemplateEncoder
{
    /// <summary>HTML encoder that leaves non-ASCII letters readable (still encodes &lt; &gt; &amp; quotes and controls).</summary>
    public static HtmlEncoder Html { get; } = HtmlEncoder.Create(UnicodeRanges.All);

    private static readonly char[] LineChars = ['\n', '\t'];

    /// <summary>HTML-encodes element text, keeping line feeds and tabs as-is (they are safe in text).</summary>
    public static string HtmlText(string text)
    {
        if (string.IsNullOrEmpty(text) || text.IndexOfAny(LineChars) < 0)
            return Html.Encode(text ?? string.Empty);

        var builder = new StringBuilder(text.Length + 16);
        var start = 0;
        for (var i = 0; i < text.Length; i++)
        {
            if (text[i] is not ('\n' or '\t'))
                continue;
            builder.Append(Html.Encode(text.Substring(start, i - start))).Append(text[i]);
            start = i + 1;
        }
        return builder.Append(Html.Encode(text.Substring(start))).ToString();
    }

    /// <summary>Replacement written for URL values with a disallowed scheme.</summary>
    public const string BlockedUrl = "about:blank#blocked";

    /// <summary>Encodes <paramref name="text"/> for <paramref name="context"/>.</summary>
    public static string Encode(string? text, TemplateEncodingContext context)
    {
        if (string.IsNullOrEmpty(text))
            return string.Empty;

        return context switch
        {
            TemplateEncodingContext.Plain => text,
            TemplateEncodingContext.UrlAttribute => Html.Encode(UrlSchemePolicy.Default.IsAllowed(text) ? text : BlockedUrl),
            TemplateEncodingContext.ImageUrlAttribute => Html.Encode(UrlSchemePolicy.WithDataImages.IsAllowed(text) ? text : BlockedUrl),
            TemplateEncodingContext.StyleAttribute or TemplateEncodingContext.Style => Html.Encode(SanitizeCssValue(text)),
            TemplateEncodingContext.Script => JavaScriptEncoder.Default.Encode(text),
            TemplateEncodingContext.Html => HtmlText(text),
            TemplateEncodingContext.Comment => Html.Encode(text).Replace("-", "&#x2D;", StringComparison.Ordinal),
            _ => Html.Encode(text)
        };
    }

    /// <summary>
    /// Guards a URL value written after a <c>/</c> or <c>\</c> already in the attribute (<paramref name="written"/>):
    /// a value starting with another slash would turn <c>/{value}</c> into <c>//host</c>, a URL on another site.
    /// That leading slash is percent-encoded (tabs and line breaks before it, which browsers drop, are removed).
    /// Any other value is returned unchanged.
    /// </summary>
    internal static string GuardUrlContinuation(string text, StringBuilder written)
    {
        ArgumentNullException.ThrowIfNull(written);
        if (string.IsNullOrEmpty(text) || !EndsWithSlash(written))
            return text;

        var start = 0;
        while (start < text.Length && text[start] is '\t' or '\n' or '\r')
            start++;
        if (start >= text.Length || text[start] is not ('/' or '\\'))
            return text;
        return string.Concat(text[start] == '/' ? "%2F" : "%5C", text.AsSpan(start + 1));
    }

    private static readonly string[] SlashEntities = ["&#x2F;", "&#x5C;", "&#47;", "&#92;", "&sol;", "&bsol;"];

    private static bool EndsWithSlash(StringBuilder written)
    {
        var end = written.Length;
        while (end > 0 && written[end - 1] is '\t' or '\n' or '\r')
            end--;
        if (end == 0)
            return false;
        if (written[end - 1] is '/' or '\\')
            return true;
        if (written[end - 1] != ';')
            return false;

        foreach (var entity in SlashEntities)
        {
            if (end < entity.Length)
                continue;
            var match = true;
            for (var i = 0; i < entity.Length && match; i++)
                match = char.ToLowerInvariant(written[end - entity.Length + i]) == char.ToLowerInvariant(entity[i]);
            if (match)
                return true;
        }
        return false;
    }

    /// <summary>
    /// Keeps a CSS value only when it consists of safe characters (letters, digits, space and
    /// <c># % . , ( ) + - _ /</c>) and contains no function-like constructs that load resources.
    /// Anything else becomes empty.
    /// </summary>
    public static string SanitizeCssValue(string value)
    {
        if (string.IsNullOrEmpty(value))
            return string.Empty;

        foreach (var c in value)
        {
            if (!(char.IsLetterOrDigit(c) || c is ' ' or '#' or '%' or '.' or ',' or '(' or ')' or '+' or '-' or '_' or '/'))
                return string.Empty;
        }

        return value.Contains("url(", StringComparison.OrdinalIgnoreCase)
            || value.Contains("expression(", StringComparison.OrdinalIgnoreCase)
            || value.Contains("image-set(", StringComparison.OrdinalIgnoreCase)
            ? string.Empty
            : value;
    }
}
