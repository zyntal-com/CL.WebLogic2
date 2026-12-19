using CL.WebLogic.Templates.Rendering;
using CL.WebLogic.Testing.Services;

namespace CL.WebLogic.Tests.Templates;

/// <summary>
/// Golden snapshots: each template under <c>Golden/theme/templates</c> is rendered by all engines
/// and compared with the committed <c>Golden/expected/{name}.html</c>. On a mismatch the actual
/// output is written next to the snapshot as <c>{name}.actual.html</c> for diffing; set
/// <c>WEBLOGIC_UPDATE_GOLDEN=1</c> to accept new output deliberately.
/// </summary>
public sealed class GoldenTemplateTests
{
    public static TheoryData<string, string> Cases()
    {
        var data = new TheoryData<string, string>();
        foreach (var file in Directory.EnumerateFiles(Path.Combine(AppContext.BaseDirectory, "Templates", "Golden", "theme", "templates"), "*.html"))
        {
            var name = Path.GetFileNameWithoutExtension(file);
            data.Add(name, "closure");
            data.Add(name, "interpreter");
            data.Add(name, "generated");
        }
        return data;
    }

    [Theory, MemberData(nameof(Cases))]
    public async Task MatchesSnapshot(string name, string engine)
    {
        ITemplateCompiler compiler = engine switch
        {
            "closure" => new ClosureTemplateCompiler(),
            "generated" => new GeneratedCompiler(),
            _ => new TemplateInterpreter()
        };
        var renderer = new TemplateTestRenderer(compiler);
        var themeRoot = Path.Combine(AppContext.BaseDirectory, "Templates", "Golden", "theme");
        foreach (var file in Directory.EnumerateFiles(themeRoot, "*.html", SearchOption.AllDirectories))
            renderer.Templates.Add(Path.GetRelativePath(themeRoot, file).Replace(Path.DirectorySeparatorChar, '/'), await File.ReadAllTextAsync(file));

        var actual = (await renderer.RenderAsync("templates/" + name, GoldenModel())).Replace("\r\n", "\n", StringComparison.Ordinal);

        var expectedPath = Path.Combine(SourceDirectory(), "Golden", "expected", name + ".html");
        if (Environment.GetEnvironmentVariable("WEBLOGIC_UPDATE_GOLDEN") == "1")
        {
            Directory.CreateDirectory(Path.GetDirectoryName(expectedPath)!);
            await File.WriteAllTextAsync(expectedPath, actual);
        }

        var expected = File.Exists(expectedPath)
            ? (await File.ReadAllTextAsync(expectedPath)).Replace("\r\n", "\n", StringComparison.Ordinal)
            : null;
        if (expected != actual)
            await File.WriteAllTextAsync(Path.ChangeExtension(expectedPath, ".actual.html"), actual);
        Assert.Equal(expected, actual);
    }

    private sealed class GeneratedCompiler : ITemplateCompiler
    {
        private readonly CL.WebLogic.Generated.WebCompiledTemplates _provider = new();
        public string Name => "generated";
        public CompiledTemplate Compile(string path, string sourceHash, CL.WebLogic.Templates.Ast.TemplateDocument document) =>
            _provider.Find(path, sourceHash, Resolve(path).ExactHash) ?? throw new InvalidOperationException($"Missing generated template: {path}");

        private static ResolvedTemplateSource Resolve(string path)
        {
            var root = Path.Combine(AppContext.BaseDirectory, "Templates", "Golden", "theme");
            var sources = Directory.EnumerateFiles(root, "*.html", SearchOption.AllDirectories)
                .ToDictionary(f => Path.GetRelativePath(root, f).Replace(Path.DirectorySeparatorChar, '/'), File.ReadAllText, StringComparer.OrdinalIgnoreCase);
            return TemplateInheritance.Resolve(path, [sources])!;
        }
    }

    [Theory]
    [InlineData(true, "a", true)]
    [InlineData(false, "b", false)]
    [InlineData(false, "unknown", true)]
    public async Task GeneratedDirectivesMatchClosure(bool flag, string kind, bool withRows)
    {
        var root = Path.Combine(AppContext.BaseDirectory, "Templates", "Golden", "theme");
        var generated = new TemplateTestRenderer(new GeneratedCompiler());
        var closure = new TemplateTestRenderer(new ClosureTemplateCompiler());
        generated.Widgets = new YieldingWidgetRenderer();
        closure.Widgets = new YieldingWidgetRenderer();
        foreach (var file in Directory.EnumerateFiles(root, "*.html", SearchOption.AllDirectories))
        {
            var relative = Path.GetRelativePath(root, file).Replace(Path.DirectorySeparatorChar, '/');
            var source = await File.ReadAllTextAsync(file);
            generated.Templates.Add(relative, source);
            closure.Templates.Add(relative, source);
        }
        var model = new Dictionary<string, object?>
        {
            ["flag"] = flag, ["kind"] = kind, ["title"] = "<unsafe & text>", ["count"] = 2, ["other"] = 2,
            ["rows"] = withRows ? new[] { new { Name = "first" }, new { Name = "<second>" } } : []
        };
        Assert.Equal(await closure.RenderAsync("partials/compiler-coverage", model), await generated.RenderAsync("partials/compiler-coverage", model));
        Assert.Equal(await closure.RenderAsync("partials/compiler-large", model), await generated.RenderAsync("partials/compiler-large", model));
    }

    [Fact]
    public async Task GeneratedLoopHonorsCancellationAndRestoresState()
    {
        var path = Path.Combine(AppContext.BaseDirectory, "Templates", "Golden", "theme", "partials", "compiler-coverage.html");
        var source = await File.ReadAllTextAsync(path);
        var provider = new CL.WebLogic.Generated.WebCompiledTemplates();
        var template = provider.Find("partials/compiler-coverage.html", CL.WebLogic.Templates.Parsing.TemplateSourceHash.Compute(source), CL.WebLogic.Templates.Parsing.TemplateSourceHash.ComputeExact(source));
        Assert.NotNull(template);
        var previousItem = new object();
        var context = new TemplateRenderContext
        {
            TemplatePath = "partials/compiler-coverage.html",
            Globals = new Dictionary<string, object?>(),
            Model = new Dictionary<string, object?> { ["flag"] = false, ["kind"] = "a", ["rows"] = new[] { "row" } },
            Output = new System.Text.StringBuilder(),
            Services = new TemplateRenderServices(null!, null!, null!, null!, null!, null!, new ClaimsTemplateAuthorizer(), null!, null!, null!, null!),
            CurrentItem = previousItem,
            CancellationToken = new CancellationToken(true)
        };
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => template.Body(context).AsTask());
        Assert.Same(previousItem, context.CurrentItem);
        Assert.Null(context.Aliases);
        Assert.Null(context.Loop);
    }

    private sealed class YieldingWidgetRenderer : ITemplateWidgetRenderer
    {
        public async Task RenderWidgetAsync(TemplateRenderContext context, string name, IReadOnlyDictionary<string, string> attributes)
        {
            await Task.Yield();
            context.Output.Append(name).Append(':').Append(attributes["value"]);
        }

        public async Task RenderAreaAsync(TemplateRenderContext context, string area)
        {
            await Task.Yield();
            context.Output.Append(area);
        }
    }

    private static Dictionary<string, object?> GoldenModel() => new(StringComparer.OrdinalIgnoreCase)
    {
        ["title"] = "<Hello & 'World'>",
        ["count"] = 3,
        ["kind"] = "a",
        ["n"] = 1234.5,
        ["x"] = "live",
        ["html"] = "<b onclick=\"steal()\">bold</b><script>alert(1)</script><a href=\"javascript:x\">j</a>",
        ["url"] = "https://example.test/a?b=1&c=2",
        ["bad_url"] = " JavaScript:alert(1)",
        ["file"] = "my file.png",
        ["color"] = "red;background:url(x)",
        ["body"] = "line 1\n<line 2>",
        ["md"] = "## Heading\n\nSome *markdown* with [a link](https://example.test) and <b>html</b>.",
        ["rows"] = new[]
        {
            new Dictionary<string, object?> { ["name"] = "a", ["tags"] = new[] { new Dictionary<string, object?> { ["t"] = "x" } } },
            new Dictionary<string, object?> { ["name"] = "b<", ["tags"] = Array.Empty<object>() }
        }
    };

    /// <summary>
    /// The source <c>Templates</c> folder (so updates and <c>.actual.html</c> land next to the committed
    /// snapshots), found by walking up from the test output. CI builds use deterministic source paths
    /// (<c>/_/…</c>), so <c>[CallerFilePath]</c> cannot be used; without a source tree the copies in
    /// the output folder are used.
    /// </summary>
    private static string SourceDirectory()
    {
        for (var dir = new DirectoryInfo(AppContext.BaseDirectory); dir is not null; dir = dir.Parent)
        {
            if (File.Exists(Path.Combine(dir.FullName, "CL.WebLogic.Tests.csproj")))
                return Path.Combine(dir.FullName, "Templates");
        }
        return Path.Combine(AppContext.BaseDirectory, "Templates");
    }
}
