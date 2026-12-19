using System.Text;
using CL.WebLogic.Diagnostics.Services;

namespace CL.WebLogic.Templates.Rendering;

/// <summary>Default <see cref="IWebTemplateRenderer"/>: resolves layouts, renders sections and the body chain.</summary>
public sealed class WebTemplateRenderer : IWebTemplateRenderer
{
    private readonly TemplateRenderServices _services;
    private readonly IEnumerable<ITemplateGlobalsProvider> _globals;
    private readonly IEnumerable<ITemplateRenderPreparer> _preparers;
    private readonly WebLogicMetrics? _metrics;

    /// <summary>Creates the renderer.</summary>
    public WebTemplateRenderer(TemplateRenderServices services, IEnumerable<ITemplateGlobalsProvider> globals, IEnumerable<ITemplateRenderPreparer>? preparers = null)
        : this(services, globals, preparers, null)
    {
    }

    /// <summary>Creates the renderer with tracing (a span per render when a listener samples it).</summary>
    public WebTemplateRenderer(TemplateRenderServices services, IEnumerable<ITemplateGlobalsProvider> globals, IEnumerable<ITemplateRenderPreparer>? preparers, WebLogicMetrics? metrics)
    {
        _preparers = preparers ?? [];
        _services = services ?? throw new ArgumentNullException(nameof(services));
        _globals = globals ?? [];
        _metrics = metrics;
    }

    /// <inheritdoc/>
    public bool Exists(string templatePath) => _services.Loader.Exists(TemplatePath.Normalize(templatePath));

    /// <inheritdoc/>
    public async Task<string> RenderAsync(TemplateRenderRequest request, CancellationToken cancellationToken)
    {
        var buffer = await RenderToBufferAsync(request, cancellationToken).ConfigureAwait(false);
        try
        {
            return buffer.ToString();
        }
        finally
        {
            _services.Builders.Return(buffer);
        }
    }

    /// <inheritdoc/>
    public async Task<RenderedTemplate> RenderBufferedAsync(TemplateRenderRequest request, CancellationToken cancellationToken) =>
        new(await RenderToBufferAsync(request, cancellationToken).ConfigureAwait(false), _services.Builders);

    /// <summary>Renders into a pooled builder; the caller returns it to <c>_services.Builders</c>.</summary>
    private async Task<StringBuilder> RenderToBufferAsync(TemplateRenderRequest request, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(request);
        var path = TemplatePath.Normalize(request.TemplatePath);
        using var activity = _metrics?.StartTemplateRender(path);
        var template = await _services.Loader.LoadAsync(path, cancellationToken).ConfigureAwait(false);

        var globals = new Dictionary<string, object?>(StringComparer.OrdinalIgnoreCase);
        foreach (var provider in _globals)
            provider.Contribute(globals, request.HttpContext);

        if (request.HttpContext is { } httpContext)
        {
            foreach (var preparer in _preparers)
                await preparer.PrepareAsync(httpContext, cancellationToken).ConfigureAwait(false);
        }

        var context = new TemplateRenderContext
        {
            TemplatePath = path,
            Model = request.Model,
            Globals = globals,
            HttpContext = request.HttpContext,
            Meta = request.Meta,
            Output = _services.Builders.Get(),
            Services = _services,
            CancellationToken = cancellationToken
        };

        try
        {
            if (request.IgnoreLayout)
            {
                TemplateOps.Enter(context, path);
                await template.Body(context).ConfigureAwait(false);
            }
            else
            {
                await RenderWithLayoutsAsync(context, template, request.DefaultLayout).ConfigureAwait(false);
            }
            return context.Output;
        }
        catch
        {
            _services.Builders.Return(context.Output);
            throw;
        }
    }

    /// <summary>
    /// Renders the template; with a layout, its body and sections are rendered first and handed
    /// to the layout (<c>{renderbody}</c> / <c>{rendersection}</c>), repeating for nested layouts.
    /// Sections defined closer to the page win over sections of the same name further out.
    /// <paramref name="defaultLayout"/> applies to the page itself when it declares no layout.
    /// </summary>
    internal static async ValueTask RenderWithLayoutsAsync(TemplateRenderContext context, CompiledTemplate template, string? defaultLayout = null)
    {
        var current = template;
        var pageLayout = template.LayoutPath ?? (string.IsNullOrWhiteSpace(defaultLayout) ? null : "/" + defaultLayout.TrimStart('/'));
        if (pageLayout is null)
        {
            TemplateOps.Enter(context, template.Path);
            try
            {
                context.TemplatePath = template.Path;
                context.DocumentTemplatePath = template.Path;
                await template.Body(context).ConfigureAwait(false);
            }
            finally
            {
                TemplateOps.Leave(context, template.Path);
            }
            return;
        }
        var sections = new Dictionary<string, StringBuilder>(StringComparer.OrdinalIgnoreCase);
        var bodies = new List<StringBuilder>();
        var visited = new List<string>();

        try
        {
            while ((ReferenceEquals(current, template) ? pageLayout : current.LayoutPath) is { } nextLayout)
            {
                TemplateOps.Enter(context, current.Path);
                visited.Add(current.Path);
                context.TemplatePath = current.Path;

                // Body and sections stay in pooled builders and are appended builder-to-builder by the layout:
                // no intermediate string per layer. They are given back once the whole document is rendered.
                var body = await TemplateOps.RenderToBuilderAsync(context, current.Body).ConfigureAwait(false);
                bodies.Add(body);
                foreach (var (name, block) in current.Sections)
                {
                    if (!sections.ContainsKey(name))
                    {
                        var section = await TemplateOps.RenderToBuilderAsync(context, block).ConfigureAwait(false);
                        sections[name] = section;
                        bodies.Add(section);
                    }
                }

                context.RenderBodyBuffer = body;
                context.SectionBuffers = sections;
                var layoutPath = TemplatePath.Normalize(nextLayout, current.Path);
                current = await context.Services.Loader.LoadAsync(layoutPath, context.CancellationToken).ConfigureAwait(false);
            }

            TemplateOps.Enter(context, current.Path);
            visited.Add(current.Path);
            context.TemplatePath = current.Path;
            context.DocumentTemplatePath = current.Path;
            await current.Body(context).ConfigureAwait(false);
        }
        finally
        {
            foreach (var path in visited)
                TemplateOps.Leave(context, path);
            context.RenderBodyBuffer = null;
            context.SectionBuffers = null;
            foreach (var buffer in bodies)
                context.Services.Builders.Return(buffer);
        }
    }
}
