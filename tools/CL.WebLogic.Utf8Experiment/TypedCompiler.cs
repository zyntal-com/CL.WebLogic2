using CL.WebLogic.Templates.Ast;
using CL.WebLogic.Templates.Rendering;

namespace CL.WebLogic.Utf8Experiment;

// Control experiment: typed tokens with the existing character output and response writer.
internal sealed class TypedCompiler(Func<TemplateSelector, Func<TemplateRenderContext, object?>?> accessor) : ITemplateCompiler
{
    /// <inheritdoc/>
    public string Name => "experimental-typed";

    /// <inheritdoc/>
    public CompiledTemplate Compile(string path, string sourceHash, TemplateDocument document) =>
        new(path, sourceHash, document.LayoutPath, Nodes(document.Nodes),
            document.Sections.ToDictionary(s => s.Name, s => Nodes(s.Body)), Name);

    private TemplateBlock Nodes(IReadOnlyList<TemplateNode> nodes)
    {
        var steps = nodes.Select(Node).ToArray();
        return async context =>
        {
            foreach (var step in steps)
                await step(context).ConfigureAwait(false);
        };
    }

    private TemplateBlock Node(TemplateNode node)
    {
        if (node is TokenNode token && accessor(token.Selector) is { } getter)
            return context =>
            {
                var value = getter(context);
                foreach (var filter in token.Filters)
                    value = context.Services.Filters.Apply(filter.Name, value, filter.Arg, context);
                TemplateOps.WriteValue(context, value, token.Context, token.Raw);
                return ValueTask.CompletedTask;
            };
        if (node is ForeachNode loop)
        {
            var body = Nodes(loop.Body);
            var empty = loop.Empty is null ? null : Nodes(loop.Empty);
            return context => TemplateOps.ForeachAsync(context, loop.Source, loop.Alias, body, empty);
        }
        return ClosureTemplateCompiler.CompileNodes([node]);
    }
}
