using System.Globalization;

namespace CL.WebLogic.Grids.Models;

/// <summary>Reads the values of the grid's query format. Null means "cannot be read": the filter is left out.</summary>
internal static class WebGridValues
{
    private const string Between = "..";

    public static string Text(string? value)
    {
        // A database may refuse a zero byte or another control character; nobody searches for one.
        var text = string.Concat((value ?? "").Select(c => char.IsControl(c) ? ' ' : c)).Trim();
        if (text.Length <= WebGridRules.MaxTextLength) return text;
        // Never through the middle of a character made of two halves, such as an emoji.
        var end = char.IsHighSurrogate(text[WebGridRules.MaxTextLength - 1]) ? WebGridRules.MaxTextLength - 1 : WebGridRules.MaxTextLength;
        return text[..end].TrimEnd();
    }

    public static WebGridFilter? Filter(WebGridRule rule, string value)
    {
        switch (rule.Kind)
        {
            case WebGridRuleKind.Text:
                var text = Text(value);
                return text.Length == 0 ? null : new WebGridTextFilter(rule.Column, text);
            case WebGridRuleKind.Number:
                return Range<decimal>(value, Number, out var min, out var max) ? new WebGridNumberFilter(rule.Column, min, max) : null;
            case WebGridRuleKind.Date:
                return Range<DateOnly>(value, Date, out var from, out var to) ? new WebGridDateFilter(rule.Column, from, to) : null;
            default:
                var asked = value.Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries)
                    .ToHashSet(StringComparer.OrdinalIgnoreCase);
                string[] picked = [.. rule.Values.Where(asked.Contains)];
                return picked.Length == 0 ? null : new WebGridChoiceFilter(rule.Column, picked);
        }
    }

    private static bool Range<T>(string value, Func<string, T?> read, out T? from, out T? to) where T : struct
    {
        (from, to) = (null, null);
        var at = value.IndexOf(Between, StringComparison.Ordinal);
        if (at < 0) return false;
        var (low, high) = (value[..at].Trim(), value[(at + Between.Length)..].Trim());
        if (low.Length > 0 && (from = read(low)) is null) return false;
        if (high.Length > 0 && (to = read(high)) is null) return false;
        return from is not null || to is not null;
    }

    // Digits with an optional leading '-' and '.' decimals: no grouping, exponent or other culture's marks.
    private static decimal? Number(string text) =>
        !text.StartsWith('.') && !text.StartsWith("-.", StringComparison.Ordinal) && !text.EndsWith('.')
        && decimal.TryParse(text, NumberStyles.AllowLeadingSign | NumberStyles.AllowDecimalPoint, CultureInfo.InvariantCulture, out var number)
            ? number
            : null;

    private static DateOnly? Date(string text) =>
        DateOnly.TryParseExact(text, "yyyy-MM-dd", CultureInfo.InvariantCulture, DateTimeStyles.None, out var date) ? date : null;
}
