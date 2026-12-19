namespace CL.WebLogic.Theming.Models;

/// <summary>
/// A resolved theme: its folders, most derived first, and the settings of the whole chain (a child's declaration
/// wins over its parent's). Templates and assets are looked up in <see cref="Roots"/> in order.
/// </summary>
public sealed class WebThemeLayers
{
    /// <summary>Creates the layers.</summary>
    public WebThemeLayers(IReadOnlyList<string> roots, IReadOnlyList<WebThemeManifest> manifests, IReadOnlyDictionary<string, WebThemeSettingDefinition> settings)
    {
        if (roots.Count == 0)
            throw new ArgumentException("A theme has at least one folder.", nameof(roots));
        Roots = roots;
        Manifests = manifests;
        Settings = settings;
        Key = string.Join('|', roots);
    }

    /// <summary>Absolute theme folders, the selected theme first, then its parent, and so on.</summary>
    public IReadOnlyList<string> Roots { get; }

    /// <summary>The manifest of each folder in <see cref="Roots"/> (empty for a folder without <c>theme.json</c>).</summary>
    public IReadOnlyList<WebThemeManifest> Manifests { get; }

    /// <summary>The settings declared across the chain.</summary>
    public IReadOnlyDictionary<string, WebThemeSettingDefinition> Settings { get; }

    /// <summary>The selected theme's folder.</summary>
    public string RootPath => Roots[0];

    /// <summary>Identifies the chain (for caches keyed per theme).</summary>
    public string Key { get; }
}
