using System.Globalization;
using System.Text;

namespace CL.WebLogic.Cms.Services;

/// <summary>Slug rules: lowercase ASCII letters, digits and single dashes, at most 200 characters.</summary>
public static class WebCmsSlugs
{
    /// <summary>The longest slug.</summary>
    public const int MaxLength = 200;

    /// <summary>True when <paramref name="slug"/> follows the rules.</summary>
    public static bool IsValid(string? slug) =>
        slug is { Length: > 0 and <= MaxLength } && slug[0] != '-' && slug[^1] != '-' && !slug.Contains("--", StringComparison.Ordinal)
        && slug.All(c => c is (>= 'a' and <= 'z') or (>= '0' and <= '9') or '-');

    /// <summary>A slug made from <paramref name="title"/> ("Hello, Wörld!" → "hello-world").</summary>
    public static string FromTitle(string? title)
    {
        var text = new StringBuilder();
        foreach (var c in (title ?? "").Normalize(NormalizationForm.FormD))
        {
            if (CharUnicodeInfo.GetUnicodeCategory(c) == UnicodeCategory.NonSpacingMark)
                continue;
            var lower = char.ToLowerInvariant(c);
            if (lower is (>= 'a' and <= 'z') or (>= '0' and <= '9'))
                text.Append(lower);
            else if (text.Length > 0 && text[^1] != '-')
                text.Append('-');
            if (text.Length >= MaxLength)
                break;
        }
        var slug = text.ToString().Trim('-');
        return slug.Length == 0 ? "entry" : slug;
    }
}
