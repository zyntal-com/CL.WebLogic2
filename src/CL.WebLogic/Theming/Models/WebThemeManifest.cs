namespace CL.WebLogic.Theming.Models;

/// <summary>
/// A theme's <c>theme.json</c>: its name, the theme it derives from (a sibling folder) and the settings it declares.
/// A folder without <c>theme.json</c> is a theme with no parent and no settings.
/// </summary>
public sealed record WebThemeManifest
{
    /// <summary>The theme's name, or null.</summary>
    public string? Name { get; init; }

    /// <summary>The folder name of the parent theme, next to this one (<c>"base"</c>), or null.</summary>
    public string? Parent { get; init; }

    /// <summary>The settings this theme declares (a child may redeclare a parent's to change its default).</summary>
    public IReadOnlyDictionary<string, WebThemeSettingDefinition> Settings { get; init; } =
        new Dictionary<string, WebThemeSettingDefinition>(StringComparer.Ordinal);
}
