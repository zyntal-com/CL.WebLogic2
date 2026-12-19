using System.Globalization;
using CL.WebLogic.Theming.Models;

namespace CL.WebLogic.Theming.Services;

/// <summary>
/// Checks theme setting values against their type. The formats are strict allow-lists (no quotes, semicolons,
/// braces, <c>url(</c> or escapes), so a valid value can be written into a <c>&lt;style&gt;</c> block as is.
/// </summary>
public static class WebThemeSettingValues
{
    private static readonly string[] Units = ["px", "rem", "em", "%", "vw", "vh", "vmin", "vmax", "ch", "ex", "pt", "fr"];

    /// <summary>True when <paramref name="value"/> is valid for <paramref name="definition"/>.</summary>
    public static bool IsValid(WebThemeSettingDefinition definition, string? value)
    {
        ArgumentNullException.ThrowIfNull(definition);
        if (value is null || value.Length > 200)
            return false;
        return definition.Type switch
        {
            WebThemeSettingType.Color => IsColor(value),
            WebThemeSettingType.Length => IsLength(value),
            WebThemeSettingType.Number => IsNumber(value),
            WebThemeSettingType.Font => IsFont(value),
            WebThemeSettingType.Url => IsUrl(value),
            WebThemeSettingType.Text => !value.Any(char.IsControl),
            WebThemeSettingType.Boolean => value is "true" or "false",
            WebThemeSettingType.Choice => definition.Choices.Contains(value, StringComparer.Ordinal) && IsFont(value),
            _ => false
        };
    }

    private static bool IsColor(string value) =>
        value.Length is 4 or 5 or 7 or 9 && value[0] == '#' && value.AsSpan(1).ContainsOnlyHex();

    private static bool IsNumber(string value) =>
        value.Length is > 0 and <= 20 && value.All(c => char.IsAsciiDigit(c) || c is '.' or '-')
        && double.TryParse(value, NumberStyles.AllowLeadingSign | NumberStyles.AllowDecimalPoint, CultureInfo.InvariantCulture, out _);

    private static bool IsLength(string value)
    {
        if (value == "0")
            return true;
        foreach (var unit in Units)
            if (value.EndsWith(unit, StringComparison.Ordinal) && IsNumber(value[..^unit.Length]))
                return true;
        return false;
    }

    // Font names and generic families separated by commas: letters, digits, spaces and hyphens only.
    private static bool IsFont(string value) =>
        value.Length > 0 && value.Split(',').All(part => part.Trim() is { Length: > 0 } name && name.All(c => char.IsAsciiLetterOrDigit(c) || c is ' ' or '-' or '_'));

    private static bool IsUrl(string value)
    {
        if (value.Any(c => char.IsControl(c) || char.IsWhiteSpace(c) || c is '"' or '\'' or '(' or ')' or '\\' or '<' or '>'))
            return false;
        if (value.StartsWith('/'))
            return !value.StartsWith("//", StringComparison.Ordinal);
        return Uri.TryCreate(value, UriKind.Absolute, out var uri) && uri.Scheme == Uri.UriSchemeHttps;
    }

    private static bool ContainsOnlyHex(this ReadOnlySpan<char> span)
    {
        foreach (var c in span)
            if (!char.IsAsciiHexDigit(c))
                return false;
        return true;
    }
}
