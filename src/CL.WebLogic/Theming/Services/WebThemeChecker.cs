using System.Text;
using CL.WebLogic.Templates.Parsing;
using CL.WebLogic.Templates.Rendering;
using CL.WebLogic.Theming.Models;

namespace CL.WebLogic.Theming.Services;

/// <summary>
/// Checks a theme: its <c>theme.json</c> chain (parents, settings), every template's syntax and every <c>{extends}</c>
/// chain (missing parents, cycles, blocks that replace nothing). Templates the engine would refuse are reported (unsafe
/// constructs such as inline <c>on*</c> handlers, unquoted attribute values, script values without
/// <c>|json</c>, and syntax errors), with file, line and column. Use it before switching a theme,
/// in a test (<c>Assert.Empty(WebThemeChecker.Check("theme"))</c>) or with the
/// <c>tools/CL.WebLogic.ThemeCheck</c> command. Reports the first problem of each file.
/// </summary>
public static class WebThemeChecker
{
    /// <summary>
    /// Checks every <c>.html</c> file under <paramref name="themeFolder"/>, skipping the assets
    /// folder (<paramref name="assetsFolder"/>, served as files, not templates) and dot-folders.
    /// </summary>
    public static IReadOnlyList<WebThemeIssue> Check(string themeFolder, string assetsFolder = "assets")
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(themeFolder);
        var root = Path.GetFullPath(themeFolder);
        if (!Directory.Exists(root))
            throw new DirectoryNotFoundException($"Theme folder '{themeFolder}' does not exist.");

        var issues = new List<WebThemeIssue>();
        IReadOnlyList<string> roots = [root];
        try
        {
            roots = WebThemeLayerLoader.Load(root).Roots;
        }
        catch (InvalidDataException ex)
        {
            issues.Add(new WebThemeIssue(WebThemeManifestReader.FileName, 1, 1, ex.Message));
        }

        // Every layer's templates, as the loader sees them: layer 0 is this theme, then each parent.
        var layers = new List<Dictionary<string, string>>();
        foreach (var layerRoot in roots)
        {
            var sources = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
            var assets = Path.GetFullPath(Path.Combine(layerRoot, assetsFolder)) + Path.DirectorySeparatorChar;
            // Links are skipped (as the template compiler does): a theme cannot pull in files from elsewhere.
            var walk = new EnumerationOptions { RecurseSubdirectories = true, AttributesToSkip = FileAttributes.ReparsePoint, IgnoreInaccessible = false };
            foreach (var file in Directory.EnumerateFiles(layerRoot, "*.html", walk).Order(StringComparer.Ordinal))
            {
                var relative = Path.GetRelativePath(layerRoot, file).Replace('\\', '/');
                if (file.StartsWith(assets, StringComparison.OrdinalIgnoreCase) || relative.Split('/').Any(s => s.StartsWith('.')))
                    continue;
                sources[relative] = File.ReadAllText(file, Encoding.UTF8);
            }
            layers.Add(sources);
        }

        var broken = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        foreach (var (relative, source) in layers[0])
        {
            if (CheckSource(source, relative) is { } issue)
            {
                issues.Add(issue);
                broken.Add(relative);
            }
        }

        // {extends} chains: a missing parent, a cycle or a block that replaces nothing only shows when resolved.
        foreach (var (relative, source) in layers[0].OrderBy(l => l.Key, StringComparer.Ordinal))
        {
            if (broken.Contains(relative) || !source.Contains("{extends:", StringComparison.OrdinalIgnoreCase))
                continue;
            try
            {
                TemplateInheritance.Resolve(relative, layers);
            }
            catch (Exception ex) when (ex is TemplateRenderException or TemplateParseException)
            {
                issues.Add(new WebThemeIssue(relative, 1, 1, ex.Message));
            }
        }
        return issues;
    }

    /// <summary>Checks one template source; null when it parses.</summary>
    public static WebThemeIssue? CheckSource(string source, string path)
    {
        ArgumentNullException.ThrowIfNull(source);
        try
        {
            TemplateParser.Parse(source, path);
            return null;
        }
        catch (TemplateParseException ex)
        {
            var message = ex.Message;
            var prefix = $"{path}({ex.Line},{ex.Column}): ";
            if (message.StartsWith(prefix, StringComparison.Ordinal))
                message = message[prefix.Length..];
            return new WebThemeIssue(path, ex.Line, ex.Column, message);
        }
    }
}
