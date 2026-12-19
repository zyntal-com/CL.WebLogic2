using CL.WebLogic.Templates.Parsing;
using CL.WebLogic.Templates.Rendering;
using CL.WebLogic.TemplateCompiler;
using CL.WebLogic.Theming.Services;

if (args.Length is not (2 or 3))
{
    Console.Error.WriteLine("Usage: CL.WebLogic.TemplateCompiler <theme-directory> <output.cs> [theme-id]");
    return 1;
}

try
{
    // The theme and its parent themes (theme.json "parent"): a template comes from the first layer that has it,
    // exactly as ThemeTemplateLoader looks it up, and {extends} chains are resolved the same way.
    var layers = WebThemeLayerLoader.Load(args[0]);
    var options = new EnumerationOptions { RecurseSubdirectories = true, AttributesToSkip = FileAttributes.ReparsePoint, IgnoreInaccessible = false };
    var sources = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
    var layerSources = new List<IReadOnlyDictionary<string, string>>();
    foreach (var root in layers.Roots)
    {
        var layerPaths = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        layerSources.Add(layerPaths);
        foreach (var file in Directory.GetFiles(root, "*.html", options).OrderBy(path => path, StringComparer.Ordinal))
        {
            var relative = Path.GetRelativePath(root, file).Replace('\\', '/');
            if (relative.StartsWith("assets/", StringComparison.OrdinalIgnoreCase) || relative.Split('/').Any(part => part.StartsWith('.')))
                continue;
            var normalized = TemplatePath.Normalize(relative);
            var text = File.ReadAllText(file);
            if (!layerPaths.TryAdd(normalized, text))
                throw new InvalidOperationException($"Duplicate normalized template path: {normalized}");
            sources.TryAdd(normalized, text);
        }
    }
    var emitter = new TemplateEmitter(args.Length == 3 ? args[2] : string.Empty);
    foreach (var path in sources.Keys.Order(StringComparer.Ordinal))
    {
        try
        {
            var resolved = TemplateInheritance.Resolve(path, layerSources)!;
            emitter.Add(path, resolved.SourceHash, resolved.ExactHash, resolved.Document);
        }
        catch (Exception ex) when (ex is not OutOfMemoryException)
        {
            throw new InvalidOperationException($"{path}: {ex.Message}", ex);
        }
    }
    var output = emitter.Finish();
    Directory.CreateDirectory(Path.GetDirectoryName(Path.GetFullPath(args[1]))!);
    if (!File.Exists(args[1]) || File.ReadAllText(args[1]) != output)
        File.WriteAllText(args[1], output);
    return 0;
}
catch (Exception ex)
{
    Console.Error.WriteLine(ex.Message);
    return 1;
}
