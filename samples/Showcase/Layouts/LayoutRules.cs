using System.Text.RegularExpressions;

namespace Showcase.Layouts;

/// <summary>Which layouts are taken. They come from a browser: every page, group and item has to be one that can be there.</summary>
public static partial class LayoutRules
{
    private const int MostGroups = 12;
    private const int LongestTitle = 60;

    private static readonly Dictionary<string, string[]> Items = new(StringComparer.Ordinal)
    {
        ["overview"] = ["a-sales", "a-orders", "a-weather", "a-goal", "a-groups", "a-notes"],
        ["links"] = ["orders", "customers", "invoices", "heating", "cameras"]
    };

    /// <summary>True when the layout is for a page we have, and everything on it is there exactly once.</summary>
    public static bool Fits(PageLayout layout)
    {
        ArgumentNullException.ThrowIfNull(layout);
        if (layout.Name is null || !Items.TryGetValue(layout.Name, out var known) || layout.Groups is not { Count: > 0 and <= MostGroups } groups)
            return false;
        if (groups.Exists(g => g is null || g.Id is null || !Id().IsMatch(g.Id) || g.Title is null || g.Title.Trim().Length is 0 or > LongestTitle || g.Items is null || g.Items.Exists(i => i is null)))
            return false;
        var items = groups.SelectMany(g => g.Items!).Select(i => i.Id).ToList();
        return groups.Select(g => g.Id).Distinct().Count() == groups.Count && items.Count == known.Length && items.Distinct().Count() == items.Count && items.TrueForAll(known.Contains);
    }

    [GeneratedRegex("^[a-z][a-z0-9-]{0,40}$")]
    private static partial Regex Id();
}
