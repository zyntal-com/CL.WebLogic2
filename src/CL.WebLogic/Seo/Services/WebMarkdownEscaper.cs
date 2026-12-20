using System.Buffers;
using System.Text;

namespace CL.WebLogic.Seo.Services;

/// <summary>
/// Escapes page text for the Markdown that <see cref="WebMarkdownConverter"/> and <c>/llms.txt</c> produce, so text
/// such as <c>[x](javascript:…)</c> or <c>&lt;img onerror&gt;</c> on a page stays text instead of becoming a live
/// link or raw HTML. Uses CommonMark backslash escapes, which every Markdown reader shows as the plain character.
/// </summary>
internal static class WebMarkdownEscaper
{
    private static readonly SearchValues<char> Special = SearchValues.Create("\\`*_[]<>");

    /// <summary>Backslash-escapes the characters that start Markdown syntax or raw HTML: <c>\ ` * _ [ ] &lt; &gt;</c>.
    /// <c>!</c>, <c>(</c> and <c>)</c> only act next to a bracket, which is always escaped, so prose keeps them plain.</summary>
    public static string Inline(string text)
    {
        ArgumentNullException.ThrowIfNull(text);
        if (text.AsSpan().IndexOfAny(Special) < 0)
            return text;
        var escaped = new StringBuilder(text.Length + 8);
        foreach (var c in text)
        {
            if (Special.Contains(c))
                escaped.Append('\\');
            escaped.Append(c);
        }
        return escaped.ToString();
    }

    /// <summary>
    /// Escapes what only means something at the start of a line (after <see cref="Inline"/>): a leading <c>-</c> or
    /// <c>+</c> (a list item), <c>=</c> (a heading underline) and a number followed by <c>.</c> or <c>)</c> (a numbered list item).
    /// </summary>
    public static string LineStart(string text)
    {
        ArgumentNullException.ThrowIfNull(text);
        var i = 0;
        while (i < text.Length && text[i] is ' ' or '\t')
            i++;
        if (i == text.Length)
            return text;
        if (text[i] is '-' or '+' or '=' or '#')
            return text.Insert(i, "\\");
        var digits = i;
        while (digits < text.Length && char.IsAsciiDigit(text[digits]))
            digits++;
        return digits > i && digits < text.Length && text[digits] is '.' or ')' ? text.Insert(digits, "\\") : text;
    }

    /// <summary>
    /// <paramref name="content"/> as an inline code span: fenced with one backtick more than its longest run of
    /// backticks, so a backtick in the text cannot end the span early.
    /// </summary>
    public static string CodeSpan(string content)
    {
        ArgumentNullException.ThrowIfNull(content);
        var fence = new string('`', LongestRun(content, '`') + 1);
        var pad = content.StartsWith('`') || content.EndsWith('`') ? " " : "";
        return fence + pad + content + pad + fence;
    }

    /// <summary>The fence for a code block holding <paramref name="content"/>: at least three backticks, and longer than any run inside it.</summary>
    public static string CodeFence(string content)
    {
        ArgumentNullException.ThrowIfNull(content);
        return new string('`', Math.Max(3, LongestRun(content, '`') + 1));
    }

    private static int LongestRun(string text, char c)
    {
        int longest = 0, run = 0;
        foreach (var ch in text)
        {
            run = ch == c ? run + 1 : 0;
            longest = Math.Max(longest, run);
        }
        return longest;
    }
}
