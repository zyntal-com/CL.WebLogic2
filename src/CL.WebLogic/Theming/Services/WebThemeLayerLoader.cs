using CL.WebLogic.Theming.Models;

namespace CL.WebLogic.Theming.Services;

/// <summary>
/// Builds a theme's <see cref="WebThemeLayers"/> by following <c>theme.json</c> <c>parent</c> entries to sibling
/// folders. At most <see cref="MaxDepth"/> layers; a cycle, a missing parent, a parent that is a link or an invalid
/// manifest is an error. No caching: <see cref="WebThemeChain"/> caches for the running site.
/// </summary>
public static class WebThemeLayerLoader
{
    /// <summary>The most layers a theme may have (itself included).</summary>
    public const int MaxDepth = 8;

    /// <summary>The layers of the theme in <paramref name="themeFolder"/>.</summary>
    /// <exception cref="InvalidDataException">The chain is not valid.</exception>
    public static WebThemeLayers Load(string themeFolder)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(themeFolder);
        var root = Path.TrimEndingDirectorySeparator(Path.GetFullPath(themeFolder));
        var roots = new List<string>();
        var manifests = new List<WebThemeManifest>();
        var folder = root;
        while (true)
        {
            if (roots.Contains(folder, StringComparer.OrdinalIgnoreCase))
                throw new InvalidDataException($"Theme '{Path.GetFileName(root)}' has a parent cycle: {string.Join(" -> ", roots.Select(Path.GetFileName))} -> {Path.GetFileName(folder)}.");
            if (roots.Count == MaxDepth)
                throw new InvalidDataException($"Theme '{Path.GetFileName(root)}' has more than {MaxDepth} layers.");
            roots.Add(folder);
            var manifest = WebThemeManifestReader.Read(folder);
            manifests.Add(manifest);
            if (manifest.Parent is null)
                break;

            var parent = Path.Combine(Path.GetDirectoryName(folder) ?? folder, manifest.Parent);
            var info = new DirectoryInfo(parent);
            if (!info.Exists)
                throw new InvalidDataException($"Theme '{Path.GetFileName(folder)}' names parent '{manifest.Parent}', but '{parent}' does not exist.");
            if (info.LinkTarget is not null)
                throw new InvalidDataException($"Theme parent '{parent}' is a link; links are refused.");
            folder = Path.TrimEndingDirectorySeparator(info.FullName);
        }

        // Parents first, so a child's declaration of the same setting wins.
        var settings = new Dictionary<string, WebThemeSettingDefinition>(StringComparer.Ordinal);
        for (var i = manifests.Count - 1; i >= 0; i--)
            foreach (var (name, definition) in manifests[i].Settings)
                settings[name] = definition;
        return new WebThemeLayers(roots, manifests, settings);
    }
}
