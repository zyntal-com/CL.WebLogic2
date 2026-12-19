using System.Buffers;
using System.Diagnostics;
using System.IO.Pipelines;
using System.Text;
using CL.WebLogic.Content.Services;
using CL.WebLogic.Localization.Services;
using CL.WebLogic.Security.Headers;
using CL.WebLogic.Templates.Ast;
using CL.WebLogic.Templates.Rendering;
using CL.WebLogic.Testing.Services;
using CL.WebLogic.Utf8Experiment;

var sources = new Dictionary<string, string>
{
    ["templates/page.html"] = "{layout:layouts/main}<h1>{model:title}</h1><ul>{foreach:model:posts as p}<li><a href=\"/posts/{p:slug}\">{p:title}</a><span>{p:author.name|upper}</span>{if:p:featured}<b>featured</b>{/if}{loop:number}</li>{empty}none{/foreach}</ul>",
    ["layouts/main.html"] = "<!doctype html><html><head><title>{model:title}</title></head><body><nav>{partial:/partials/nav}</nav><main>{renderbody}</main></body></html>",
    ["partials/nav.html"] = "<a href=\"/\">Home</a> {if:auth}Account{else}Sign in{/if}"
};
var loader = new InMemoryTemplateLoader(new ClosureTemplateCompiler());
foreach (var source in sources) loader.Add(source.Key, source.Value);
var services = new TemplateRenderServices(loader, new TemplateFilterRegistry([]), new NullTemplateCsrfProvider(),
    new NullTemplateWidgetRenderer(), new NullTemplateScriptProvider(), new PrefixAssetUrlResolver("/assets"),
    new ClaimsTemplateAuthorizer(), new PassthroughTextLocalizer(), new CspNonceProvider(),
    new WebMarkdownRenderer(), new WebHtmlSanitizer(), NullTemplateFormRenderer.Instance);
var renderer = new WebTemplateRenderer(services, []);
var typedLoader = new InMemoryTemplateLoader(new TypedCompiler(Accessor));
foreach (var source in sources) typedLoader.Add(source.Key, source.Value);
var typedRenderer = new WebTemplateRenderer(new TemplateRenderServices(typedLoader, services.Filters,
    services.Csrf, services.Widgets, services.Scripts, services.Assets, services.Authorizer,
    services.Localizer, services.Nonce, services.Markdown, services.Sanitizer, services.Forms), []);
var generic = new Utf8Plan(sources).Compile("templates/page.html");
var typed = new Utf8Plan(sources, Accessor).Compile("templates/page.html");
var bytes = new ArrayBufferWriter<byte>(16384);
var scratch = new StringBuilder(256);
var globals = new Dictionary<string, object?>();
var writer = PipeWriter.Create(Stream.Null);

void Render(Action<TemplateRenderContext, ArrayBufferWriter<byte>> plan, Page model, CancellationToken token = default)
{
    bytes.Clear();
    scratch.Clear();
    plan(new TemplateRenderContext { TemplatePath = "templates/page.html", Model = model,
        Globals = globals, Services = services, Output = scratch, CancellationToken = token }, bytes);
}

foreach (var count in new[] { 0, 1, 20, 100 })
{
    var model = Model(count);
    var reference = Encoding.UTF8.GetBytes(await renderer.RenderAsync(new TemplateRenderRequest
        { TemplatePath = "templates/page", Model = model }, default));
    var typedText = await typedRenderer.RenderAsync(new TemplateRenderRequest { TemplatePath = "templates/page", Model = model }, default);
    if (!reference.AsSpan().SequenceEqual(Encoding.UTF8.GetBytes(typedText)))
        throw new InvalidOperationException("Typed character output mismatch");
    using var responseStream = new MemoryStream();
    var responseWriter = PipeWriter.Create(responseStream, new StreamPipeWriterOptions(leaveOpen: true));
    using (var rendered = await renderer.RenderBufferedAsync(new TemplateRenderRequest
        { TemplatePath = "templates/page", Model = model }, default))
        await rendered.WriteToAsync(responseWriter, default);
    await responseWriter.CompleteAsync();
    if (!reference.AsSpan().SequenceEqual(responseStream.ToArray()))
        throw new InvalidOperationException("Baseline response bytes mismatch");
    foreach (var plan in new[] { generic, typed })
    {
        Render(plan, model);
        if (!reference.AsSpan().SequenceEqual(bytes.WrittenSpan)) throw new InvalidOperationException("Output mismatch");
        try { Render(plan, model, new CancellationToken(true)); throw new InvalidOperationException("Cancellation ignored"); }
        catch (OperationCanceledException) { }
    }
    Console.WriteLine($"Parity + cancellation passed: {count} posts, {reference.Length} UTF-8 bytes");
}

if (args.Contains("--verify-only", StringComparer.Ordinal))
{
    await writer.CompleteAsync();
    return;
}

var benchmarkModel = Model(20);
var request = new TemplateRenderRequest { TemplatePath = "templates/page", Model = benchmarkModel };
var cases = new (string Name, Func<ValueTask> Run)[]
{
    ("closure + response", async () => { using var rendered = await renderer.RenderBufferedAsync(request, default); await rendered.WriteToAsync(writer, default); }),
    ("typed characters + response", async () => { using var rendered = await typedRenderer.RenderBufferedAsync(request, default); await rendered.WriteToAsync(writer, default); }),
    ("UTF8 generic + response", async () => { Render(generic, benchmarkModel); await writer.WriteAsync(bytes.WrittenMemory); }),
    ("UTF8 typed + response", async () => { Render(typed, benchmarkModel); await writer.WriteAsync(bytes.WrittenMemory); })
};
foreach (var entry in cases) for (var i = 0; i < 10000; i++) await entry.Run();
var results = cases.Select(_ => new List<(double Us, double Bytes)>()).ToArray();
for (var round = 0; round < 9; round++)
{
    for (var offset = 0; offset < cases.Length; offset++)
    {
        var index = (round + offset) % cases.Length;
        const int iterations = 20000;
        var allocated = GC.GetTotalAllocatedBytes(true);
        var watch = Stopwatch.StartNew();
        for (var i = 0; i < iterations; i++) await cases[index].Run();
        watch.Stop();
        var row = (watch.Elapsed.TotalMicroseconds / iterations, (GC.GetTotalAllocatedBytes(true) - allocated) / (double)iterations);
        results[index].Add(row);
        Console.WriteLine($"round {round}: {cases[index].Name}: {row.Item1:F3} us, {row.Item2:F0} B");
    }
}
for (var i = 0; i < cases.Length; i++)
    Console.WriteLine($"MEDIAN {cases[i].Name}: {results[i].OrderBy(x => x.Us).ElementAt(4).Us:F3} us; {results[i].OrderBy(x => x.Bytes).ElementAt(4).Bytes:F0} B");
await writer.CompleteAsync();

static Page Model(int count) => new("Posts <&> café 😀", Enumerable.Range(0, count)
    .Select(i => new Post($"post-{i}", $"Title {i} <&> 😀", new Author("Jane café"), i % 3 == 0)).ToList());

static Func<TemplateRenderContext, object?>? Accessor(TemplateSelector selector)
{
    if (selector.Scope == TemplateScope.Model && selector.Key == "title")
        return c => c.Model is Page p ? p.Title : TemplateValueResolver.Resolve(c, selector);
    if (selector.Scope == TemplateScope.Alias && selector.Alias == "p")
        return c =>
        {
            if (c.Aliases?.TryGetValue("p", out var item) != true || item is not Post post)
                return TemplateValueResolver.Resolve(c, selector);
            return selector.Key switch
            {
                "slug" => post.Slug,
                "title" => post.Title,
                "author.name" => post.Author.Name,
                _ => TemplateValueResolver.Resolve(c, selector)
            };
        };
    return null;
}

internal sealed record Page(string Title, List<Post> Posts);
internal sealed record Post(string Slug, string Title, Author Author, bool Featured);
internal sealed record Author(string Name);
