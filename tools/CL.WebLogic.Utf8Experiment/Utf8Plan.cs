using System.Buffers;
using System.Text;
using CL.WebLogic.Templates.Ast;
using CL.WebLogic.Templates.Parsing;
using CL.WebLogic.Templates.Rendering;

namespace CL.WebLogic.Utf8Experiment;

// Deliberately bounded experiment, not a production template engine. Unknown constructs fail closed.
internal sealed class Utf8Plan
{
    private readonly Dictionary<string, TemplateDocument> _documents;
    private readonly Func<TemplateSelector, Func<TemplateRenderContext, object?>?>? _accessor;

    internal Utf8Plan(Dictionary<string, string> sources,
        Func<TemplateSelector, Func<TemplateRenderContext, object?>?>? accessor = null)
    {
        _documents = sources.ToDictionary(x => x.Key, x => TemplateParser.Parse(x.Value, x.Key));
        _accessor = accessor;
    }

    internal Action<TemplateRenderContext, ArrayBufferWriter<byte>> Compile(string path)
    {
        var document = _documents[path];
        if (document.Sections.Count != 0)
            throw new NotSupportedException("Sections are outside this experiment.");
        var body = Nodes(document.Nodes, path);
        if (document.LayoutPath is null)
            return body;
        var layoutPath = TemplatePath.Normalize(document.LayoutPath, path);
        if (_documents[layoutPath].LayoutPath is not null)
            throw new NotSupportedException("Nested layouts are outside this experiment.");
        // Buffers belong to this single-worker plan; a server must rent one state per render.
        var bodyBuffer = new ArrayBufferWriter<byte>(16384);
        var layout = Nodes(_documents[layoutPath].Nodes, layoutPath, (_, output) => output.Write(bodyBuffer.WrittenSpan));
        return (context, output) =>
        {
            bodyBuffer.Clear();
            body(context, bodyBuffer);
            layout(context, output);
        };
    }

    private Action<TemplateRenderContext, ArrayBufferWriter<byte>> Nodes(
        IReadOnlyList<TemplateNode> nodes, string path,
        Action<TemplateRenderContext, ArrayBufferWriter<byte>>? body = null)
    {
        var steps = nodes.Select(node => Node(node, path, body)).ToArray();
        return (context, output) =>
        {
            foreach (var step in steps)
            {
                context.CancellationToken.ThrowIfCancellationRequested();
                step(context, output);
            }
        };
    }

    private Action<TemplateRenderContext, ArrayBufferWriter<byte>> Node(TemplateNode node, string path,
        Action<TemplateRenderContext, ArrayBufferWriter<byte>>? body)
    {
        switch (node)
        {
            case LiteralNode literal:
                var bytes = Encoding.UTF8.GetBytes(literal.Text);
                return (_, output) => output.Write(bytes);
            case KeywordNode { Keyword: TemplateKeyword.RenderBody }:
                return body ?? throw new NotSupportedException("Missing body.");
            case TokenNode token:
                var getter = _accessor?.Invoke(token.Selector);
                return (context, output) =>
                {
                    var value = getter is null ? TemplateOps.Evaluate(context, token.Selector, token.Filters) : getter(context);
                    if (getter is not null)
                        foreach (var filter in token.Filters)
                            value = context.Services.Filters.Apply(filter.Name, value, filter.Arg, context);
                    TemplateOps.WriteValue(context, value, token.Context, token.Raw);
                    Drain(context, output);
                };
            case ForeachNode loop:
                var loopBody = Nodes(loop.Body, path);
                var empty = loop.Empty is null ? null : Nodes(loop.Empty, path);
                return (context, output) =>
                {
                    // The shared operation retains snapshot, alias, loop state and cancellation semantics.
                    var pending = TemplateOps.ForeachAsync(context, loop.Source, loop.Alias,
                        c => { loopBody(c, output); return ValueTask.CompletedTask; },
                        empty is null ? null : c => { empty(c, output); return ValueTask.CompletedTask; });
                    if (!pending.IsCompletedSuccessfully)
                        throw new NotSupportedException("Asynchronous work is outside this experiment.");
                };
            case IfNode conditional:
                var branches = conditional.Branches.Select(b => (b.Condition, Block: Nodes(b.Body, path))).ToArray();
                var otherwise = conditional.Else is null ? null : Nodes(conditional.Else, path);
                return (context, output) =>
                {
                    foreach (var branch in branches)
                        if (TemplateOps.Test(context, branch.Condition))
                        {
                            branch.Block(context, output);
                            return;
                        }
                    otherwise?.Invoke(context, output);
                };
            case PartialNode include when include.Arguments.Count == 0:
                var partialPath = TemplatePath.Normalize(include.Path, path);
                var partialBody = Nodes(_documents[partialPath].Nodes, partialPath);
                return (context, output) => partialBody(context, output);
            default:
                throw new NotSupportedException($"Unsupported experiment node: {node.GetType().Name}");
        }
    }

    private static void Drain(TemplateRenderContext context, ArrayBufferWriter<byte> output)
    {
        var length = context.Output.Length;
        char[]? rented = null;
        Span<char> text = length <= 512 ? stackalloc char[length] : (rented = ArrayPool<char>.Shared.Rent(length)).AsSpan(0, length);
        try
        {
            context.Output.CopyTo(0, text, length);
            var destination = output.GetSpan(Encoding.UTF8.GetMaxByteCount(length));
            output.Advance(Encoding.UTF8.GetBytes(text, destination));
            context.Output.Clear();
        }
        finally
        {
            if (rented is not null) ArrayPool<char>.Shared.Return(rented, clearArray: true);
        }
    }
}

