using System.Text;
using CL.WebLogic.Templates.Ast;
using CL.WebLogic.Templates.Parsing;
using CL.WebLogic.Templates.Rendering;
using CL.WebLogic.Theming.Models;

namespace CL.WebLogic.Theming.Services;

/// <summary>
/// Checks a theme: its <c>theme.json</c> chain (parents, settings), every template's syntax and every <c>{extends}</c>
/// chain (missing parents, cycles, blocks that replace nothing), and every <c>{layout:}</c> and <c>{partial:}</c> target
/// (looked for in the theme, its parents and the plugin template folders given). Templates the engine would refuse are reported (unsafe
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
    public static IReadOnlyList<WebThemeIssue> Check(string themeFolder, string assetsFolder = "assets") =>
        Check(themeFolder, assetsFolder, []);

    /// <summary>
    /// <see cref="Check(string, string)"/> for a theme that uses templates of plugins: each of
    /// <paramref name="pluginTemplateFolders"/> holds what a plugin contributes (<c>MapTemplates</c>), laid out like a
    /// theme. They count as present, after the theme and its parents; their own templates are not checked.
    /// </summary>
    public static IReadOnlyList<WebThemeIssue> Check(string themeFolder, string assetsFolder, IReadOnlyList<string> pluginTemplateFolders)
    {
        ArgumentNullException.ThrowIfNull(pluginTemplateFolders);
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
        foreach (var layerRoot in roots.Concat(pluginTemplateFolders.Select(Path.GetFullPath)))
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
        // {layout} and {partial} are checked on the resolved template, as their relative paths start from it.
        foreach (var (relative, source) in layers[0].OrderBy(l => l.Key, StringComparer.Ordinal))
        {
            if (broken.Contains(relative))
                continue;
            try
            {
                var document = source.Contains("{extends:", StringComparison.OrdinalIgnoreCase)
                    ? TemplateInheritance.Resolve(relative, layers)!.Document
                    : TemplateParser.Parse(source, relative);
                CheckReferences(document, relative, source, layers, issues);
            }
            catch (Exception ex) when (ex is TemplateRenderException or TemplateParseException)
            {
                issues.Add(new WebThemeIssue(relative, 1, 1, ex.Message));
            }
        }
        return issues;
    }

    private static void CheckReferences(TemplateDocument document, string relative, string source,
        List<Dictionary<string, string>> layers, List<WebThemeIssue> issues)
    {
        var references = new List<(string Kind, string Target)>();
        if (document.LayoutPath is { } layout)
            references.Add(("layout", layout));
        CollectPartials(document.Nodes, references);
        foreach (var section in document.Sections)
            CollectPartials(section.Body, references);

        foreach (var (kind, target) in references.Distinct())
        {
            // A name put together at run time cannot be checked here.
            if (target.Contains('{'))
                continue;
            string message;
            try
            {
                var path = TemplatePath.Normalize(target, relative);
                if (layers.Any(l => l.ContainsKey(path)))
                    continue;
                message = $"{{{kind}:{target}}} has no template: '{path}' does not exist.";
            }
            catch (TemplateRenderException ex)
            {
                message = ex.Message;
            }
            // Where it is written, when it is this file (not a template it extends).
            var at = source.IndexOf($"{{{kind}:{target}", StringComparison.OrdinalIgnoreCase);
            var before = at < 0 ? "" : source[..at];
            issues.Add(new WebThemeIssue(relative, before.Count(c => c == '\n') + 1, before.Length - before.LastIndexOf('\n'), message));
        }
    }

    private static void CollectPartials(IReadOnlyList<TemplateNode> nodes, List<(string Kind, string Target)> references)
    {
        foreach (var node in nodes)
        {
            switch (node)
            {
                case PartialNode partial:
                    references.Add(("partial", partial.Path));
                    break;
                case BlockNode block:
                    CollectPartials(block.Body, references);
                    break;
                case ForeachNode loop:
                    CollectPartials(loop.Body, references);
                    CollectPartials(loop.Empty ?? [], references);
                    break;
                case IfNode condition:
                    foreach (var branch in condition.Branches)
                        CollectPartials(branch.Body, references);
                    CollectPartials(condition.Else ?? [], references);
                    break;
                case SwitchNode choice:
                    foreach (var option in choice.Cases)
                        CollectPartials(option.Body, references);
                    CollectPartials(choice.Default ?? [], references);
                    break;
            }
        }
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
