namespace CL.WebLogic.Theming.Services;

/// <summary>
/// How theme file paths compare on this platform: ignoring case on Windows, exactly elsewhere. Caches keyed by theme
/// paths use it so sibling themes such as <c>Shop</c> and <c>shop</c> on Linux never share an entry.
/// </summary>
internal static class ThemePaths
{
    /// <summary>The comparison for theme paths.</summary>
    public static readonly StringComparison Comparison =
        OperatingSystem.IsWindows() ? StringComparison.OrdinalIgnoreCase : StringComparison.Ordinal;

    /// <summary>The comparer for dictionaries keyed by theme paths.</summary>
    public static readonly StringComparer Comparer =
        OperatingSystem.IsWindows() ? StringComparer.OrdinalIgnoreCase : StringComparer.Ordinal;
}
