using CL.WebLogic.Templates.Ast;
using CL.WebLogic.Templates.Parsing;

namespace CL.WebLogic.Templates.Rendering;

/// <summary>
/// Template inheritance: a template that starts with <c>{extends:path}</c> replaces <c>{block:name}</c> parts of the
/// template it extends, and <c>{parent}</c> inside a replacing block writes the replaced content. Resolved when a
/// template is loaded, so every engine renders an ordinary document. A replacing block the parent does not have is an
/// error, as is a chain longer than <see cref="MaxDepth"/> or a cycle.
/// </summary>
public static class TemplateInheritance
{
    /// <summary>The longest <c>{extends}</c> chain.</summary>
    public const int MaxDepth = 10;

    /// <summary>The <c>{extends}</c> target that means "this template, from the next layer down" (a parent theme or a plugin).</summary>
    public const string ParentLayer = "parent";

    /// <summary>
    /// Reads <paramref name="path"/> and resolves its <c>{extends}</c> chain with <paramref name="read"/>. Null when the
    /// template does not exist.
    /// </summary>
    public static async ValueTask<ResolvedTemplateSource?> ResolveAsync(string path, TemplateSourceReader read, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(path);
        ArgumentNullException.ThrowIfNull(read);
        if (await read(path, 0, cancellationToken).ConfigureAwait(false) is not { } file)
            return null;

        var documents = new List<TemplateDocument> { TemplateParser.Parse(file.Source, path) };
        var sources = new List<string> { file.Source };
        var chain = new List<(string Path, int Layer)> { (path, file.Layer) };
        while (documents[^1].ExtendsPath is { } extends)
        {
            var (currentPath, currentLayer) = chain[^1];
            var fromLayer = string.Equals(extends.Trim(), ParentLayer, StringComparison.OrdinalIgnoreCase);
            var parentPath = fromLayer ? currentPath : TemplatePath.Normalize(extends, currentPath);
            var minimumLayer = fromLayer ? currentLayer + 1 : 0;
            if (chain.Count > MaxDepth)
                throw new TemplateRenderException($"The {{extends}} chain is longer than {MaxDepth} templates.", path);
            var parent = await read(parentPath, minimumLayer, cancellationToken).ConfigureAwait(false)
                ?? throw new TemplateRenderException(fromLayer
                    ? $"It extends 'parent', but no parent theme or plugin has '{parentPath}'."
                    : $"It extends '{parentPath}', which does not exist.", currentPath);
            if (chain.Contains((parentPath, parent.Layer)))
                throw new TemplateRenderException($"Templates extend each other in a cycle: {string.Join(" -> ", chain.Select(c => c.Path))} -> {parentPath}.", path);
            documents.Add(TemplateParser.Parse(parent.Source, parentPath));
            sources.Add(parent.Source);
            chain.Add((parentPath, parent.Layer));
        }

        var merged = documents[^1];
        for (var i = documents.Count - 2; i >= 0; i--)
            merged = Merge(documents[i], merged, chain[i].Path);

        // A single template keeps its own hashes, so compiled templates of themes without {extends} still match.
        var combined = sources.Count == 1 ? file.Source : string.Join("\0{extends}\0", sources);
        return new ResolvedTemplateSource(merged, TemplateSourceHash.Compute(combined), TemplateSourceHash.ComputeExact(combined), [.. chain.Select(c => c.Path)]);
    }

    /// <summary>Synchronous <see cref="ResolveAsync"/> over layered sources (build tools, tests): <paramref name="layers"/>[0] is the top layer.</summary>
    public static ResolvedTemplateSource? Resolve(string path, IReadOnlyList<IReadOnlyDictionary<string, string>> layers)
    {
        ArgumentNullException.ThrowIfNull(layers);
        var task = ResolveAsync(path, (p, minimum, _) =>
        {
            for (var i = minimum; i < layers.Count; i++)
                if (layers[i].TryGetValue(p, out var source))
                    return ValueTask.FromResult<TemplateSourceFile?>(new TemplateSourceFile(source, i));
            return ValueTask.FromResult<TemplateSourceFile?>(null);
        }, CancellationToken.None);
        return task.IsCompleted ? task.Result : task.AsTask().GetAwaiter().GetResult();
    }

    /// <summary>
    /// Replaces the blocks of <paramref name="parent"/> (already resolved) with those of <paramref name="child"/>.
    /// The result keeps the parent's layout, and its sections plus the child's (the child's win by name).
    /// </summary>
    public static TemplateDocument Merge(TemplateDocument child, TemplateDocument parent, string? childPath = null)
    {
        ArgumentNullException.ThrowIfNull(child);
        ArgumentNullException.ThrowIfNull(parent);
        var replacements = child.Nodes.OfType<BlockNode>().ToDictionary(b => b.Name, StringComparer.OrdinalIgnoreCase);
        var parentBlocks = new Dictionary<string, BlockNode>(StringComparer.OrdinalIgnoreCase);
        Collect(parent.Nodes, parentBlocks);
        foreach (var name in replacements.Keys)
        {
            if (!parentBlocks.ContainsKey(name))
                throw new TemplateRenderException($"Block '{name}' replaces nothing: the template it extends has no such block.", childPath);
        }

        var nodes = Replace(parent.Nodes, replacements, parentBlocks, childPath);
        var childSections = child.Sections.Select(s => s.Name).ToHashSet(StringComparer.OrdinalIgnoreCase);
        var sections = parent.Sections.Where(s => !childSections.Contains(s.Name)).Concat(child.Sections).ToList();
        return new TemplateDocument(parent.LayoutPath, nodes, sections);
    }

    /// <summary>The nodes with every <see cref="BlockNode"/> replaced by its content (blocks render where they stand).</summary>
    public static IReadOnlyList<TemplateNode> Inline(IReadOnlyList<TemplateNode> nodes)
    {
        ArgumentNullException.ThrowIfNull(nodes);
        if (!nodes.Any(n => n is BlockNode))
            return nodes;
        var flat = new List<TemplateNode>(nodes.Count);
        foreach (var node in nodes)
        {
            if (node is BlockNode block)
                flat.AddRange(Inline(block.Body));
            else
                flat.Add(node);
        }
        return flat;
    }

    private static void Collect(IReadOnlyList<TemplateNode> nodes, Dictionary<string, BlockNode> blocks)
    {
        foreach (var node in nodes)
        {
            if (node is not BlockNode block)
                continue;
            blocks[block.Name] = block;
            Collect(block.Body, blocks);
        }
    }

    private static List<TemplateNode> Replace(IReadOnlyList<TemplateNode> nodes, Dictionary<string, BlockNode> replacements,
        Dictionary<string, BlockNode> parentBlocks, string? childPath)
    {
        var result = new List<TemplateNode>(nodes.Count);
        foreach (var node in nodes)
        {
            if (node is not BlockNode block)
            {
                result.Add(node);
                continue;
            }
            result.Add(replacements.TryGetValue(block.Name, out var replacement)
                ? new BlockNode(block.Name, SubstituteParent(replacement.Body, block.Name, replacements, parentBlocks, childPath))
                : new BlockNode(block.Name, Replace(block.Body, replacements, parentBlocks, childPath)));
        }
        return result;
    }

    // {parent} inside block 'name' becomes the parent's content of that block; blocks nested in a replacement keep
    // their names, so a template further down the chain can still replace them.
    private static List<TemplateNode> SubstituteParent(IReadOnlyList<TemplateNode> nodes, string name, Dictionary<string, BlockNode> replacements,
        Dictionary<string, BlockNode> parentBlocks, string? childPath)
    {
        var result = new List<TemplateNode>(nodes.Count);
        foreach (var node in nodes)
        {
            switch (node)
            {
                case ParentNode:
                    if (!parentBlocks.TryGetValue(name, out var original))
                        throw new TemplateRenderException($"{{parent}} in block '{name}': the template it extends has no such block.", childPath);
                    result.AddRange(Replace(original.Body, replacements, parentBlocks, childPath));
                    break;
                case BlockNode nested:
                    result.Add(new BlockNode(nested.Name, SubstituteParent(nested.Body, nested.Name, replacements, parentBlocks, childPath)));
                    break;
                default:
                    result.Add(node);
                    break;
            }
        }
        return result;
    }
}
