using CL.WebLogic.Configuration.Models;
using CL.WebLogic.Templates.Parsing;
using CL.WebLogic.Templates.Rendering;
using CL.WebLogic.Testing.Services;
using CL.WebLogic.Theming.Services;

namespace CL.WebLogic.Tests.Theming;

public sealed class CompiledTemplateLoaderTests
{
    [Fact]
    public async Task ActualGeneratedProviderIsSelectedByThemeLoader()
    {
        using var context = new FakeWebLogicContext(new WebLogicConfig());
        var root = new TestRoot(Path.Combine(AppContext.BaseDirectory, "Templates", "Golden", "theme"));
        var loader = new ThemeTemplateLoader(root, context.Config, new TemplateInterpreter(), new ClosureTemplateCompiler(), time: null, contributed: null, compiled: [new CL.WebLogic.Generated.WebCompiledTemplates()]);
        Assert.Equal("generated", (await loader.LoadAsync("partials/compiler-coverage.html", CancellationToken.None)).Engine);
    }

    [Fact]
    public async Task MatchingSourceUsesProviderAndChangedSourceFallsBack()
    {
        using var context = new FakeWebLogicContext(new WebLogicConfig { Theme = new ThemeConfig { TemplateChangeCheckSeconds = 1 } });
        var root = new TestRoot(context.DataDirectory);
        var path = Path.Combine(root.RootPath, "templates", "test.html");
        Directory.CreateDirectory(Path.GetDirectoryName(path)!);
        await File.WriteAllTextAsync(path, "hello");
        var provider = new TestProvider("templates/test.html", "hello");
        var loader = new ThemeTemplateLoader(root, context.Config, new TemplateInterpreter(), new ClosureTemplateCompiler(), time: null, contributed: null, compiled: [provider]);

        Assert.Equal("generated", (await loader.LoadAsync("templates/test.html", CancellationToken.None)).Engine);
        await File.WriteAllTextAsync(path, "changed");
        loader.Invalidate();
        Assert.Equal("closure", (await loader.LoadAsync("templates/test.html", CancellationToken.None)).Engine);
    }

    [Fact]
    public async Task InterpreterDoesNotUseProvider()
    {
        using var context = new FakeWebLogicContext(new WebLogicConfig { Theme = new ThemeConfig { TemplateEngine = TemplateEngineKind.Interpreter } });
        var root = new TestRoot(context.DataDirectory);
        var path = Path.Combine(root.RootPath, "templates", "test.html");
        Directory.CreateDirectory(Path.GetDirectoryName(path)!);
        await File.WriteAllTextAsync(path, "hello");
        var loader = new ThemeTemplateLoader(root, context.Config, new TemplateInterpreter(), new ClosureTemplateCompiler(), time: null, contributed: null, compiled: [new TestProvider("templates/test.html", "hello")]);
        Assert.Equal("interpreter", (await loader.LoadAsync("templates/test.html", CancellationToken.None)).Engine);
    }

    [Fact]
    public async Task DeletedOverrideUsesCurrentContributedTemplate()
    {
        using var context = new FakeWebLogicContext(new WebLogicConfig());
        var root = new TestRoot(context.DataDirectory);
        var path = Path.Combine(root.RootPath, "templates", "test.html");
        Directory.CreateDirectory(Path.GetDirectoryName(path)!);
        await File.WriteAllTextAsync(path, "theme");
        var contributions = new WebContributedTemplates();
        contributions.Add(new object(), new Dictionary<string, string> { ["templates/test.html"] = "plugin" });
        var loader = new ThemeTemplateLoader(root, context.Config, new TemplateInterpreter(), new ClosureTemplateCompiler(), time: null, contributed: contributions, compiled: [new TestProvider("templates/test.html", "theme")]);
        Assert.Equal("generated", (await loader.LoadAsync("templates/test.html", CancellationToken.None)).Engine);
        File.Delete(path);
        loader.Invalidate();
        var fallback = await loader.LoadAsync("templates/test.html", CancellationToken.None);
        Assert.Equal("closure", fallback.Engine);
        Assert.Equal(TemplateSourceHash.Compute("plugin"), fallback.SourceHash);
    }

    [Fact]
    public async Task DuplicateProvidersAreRejected()
    {
        using var context = new FakeWebLogicContext(new WebLogicConfig());
        var root = new TestRoot(context.DataDirectory);
        var path = Path.Combine(root.RootPath, "templates", "test.html");
        Directory.CreateDirectory(Path.GetDirectoryName(path)!);
        await File.WriteAllTextAsync(path, "hello");
        var loader = new ThemeTemplateLoader(root, context.Config, new TemplateInterpreter(), new ClosureTemplateCompiler(), time: null, contributed: null, compiled: [new TestProvider("templates/test.html", "hello"), new TestProvider("templates/test.html", "hello")]);
        await Assert.ThrowsAsync<InvalidOperationException>(async () => await loader.LoadAsync("templates/test.html", CancellationToken.None));
    }

    [Fact]
    public async Task DifferentLineEndingsDoNotUseGeneratedTemplate()
    {
        using var context = new FakeWebLogicContext(new WebLogicConfig());
        var root = new TestRoot(context.DataDirectory);
        var path = Path.Combine(root.RootPath, "templates", "test.html");
        Directory.CreateDirectory(Path.GetDirectoryName(path)!);
        await File.WriteAllTextAsync(path, "one\ntwo");
        var loader = new ThemeTemplateLoader(root, context.Config, new TemplateInterpreter(), new ClosureTemplateCompiler(), time: null, contributed: null, compiled: [new TestProvider("templates/test.html", "one\r\ntwo")]);
        Assert.Equal("closure", (await loader.LoadAsync("templates/test.html", CancellationToken.None)).Engine);
    }

    [Fact]
    public async Task UnsupportedFormatFallsBackToClosure()
    {
        using var context = new FakeWebLogicContext(new WebLogicConfig());
        var root = new TestRoot(context.DataDirectory);
        var path = Path.Combine(root.RootPath, "templates", "test.html");
        Directory.CreateDirectory(Path.GetDirectoryName(path)!);
        await File.WriteAllTextAsync(path, "hello");
        var loader = new ThemeTemplateLoader(root, context.Config, new TemplateInterpreter(), new ClosureTemplateCompiler(), null, null, [new TestProvider("templates/test.html", "hello", -1)]);
        Assert.Equal("closure", (await loader.LoadAsync("templates/test.html", CancellationToken.None)).Engine);

        // The templates of an older tool: nobody should have to notice by the slower first request.
        _ = new ThemeTemplateLoader(new WebActiveTheme(root, new WebThemeChain(context.Config), []), context.Config, new TemplateInterpreter(), new ClosureTemplateCompiler(), null, null,
            [new TestProvider("templates/test.html", "hello", 2), new TestProvider("templates/test.html", "hello")], context);
        var entry = Assert.Single(context.Log.Entries, e => e.Message.Contains("TemplateCompiler"));
        Assert.Contains("format 2, this version reads 3", entry.Message);
    }

    [Fact]
    public async Task ConfigReloadSwitchesEngineEvenWithImmutableCache()
    {
        using var context = new FakeWebLogicContext(new WebLogicConfig { Theme = new ThemeConfig { TemplateChangeCheckSeconds = 0 } });
        var root = new TestRoot(context.DataDirectory);
        var path = Path.Combine(root.RootPath, "templates", "test.html");
        Directory.CreateDirectory(Path.GetDirectoryName(path)!);
        await File.WriteAllTextAsync(path, "hello");
        var loader = new ThemeTemplateLoader(root, context.Config, new TemplateInterpreter(), new ClosureTemplateCompiler(), null, null, [new TestProvider("templates/test.html", "hello")]);
        Assert.Equal("generated", (await loader.LoadAsync("templates/test.html", CancellationToken.None)).Engine);
        context.Config.Swap(new WebLogicConfig { Theme = new ThemeConfig { TemplateChangeCheckSeconds = 0, TemplateEngine = TemplateEngineKind.Interpreter } });
        Assert.Equal("interpreter", (await loader.LoadAsync("templates/test.html", CancellationToken.None)).Engine);
        context.Config.Swap(new WebLogicConfig { Theme = new ThemeConfig { TemplateChangeCheckSeconds = 0 } });
        Assert.Equal("generated", (await loader.LoadAsync("templates/test.html", CancellationToken.None)).Engine);
    }

    [Fact]
    public async Task ThemeIdentityChangeInvalidatesCachedGeneratedTemplate()
    {
        using var context = new FakeWebLogicContext(new WebLogicConfig { Theme = new ThemeConfig { TemplateChangeCheckSeconds = 0, CompiledTemplateId = "one" } });
        var root = new TestRoot(context.DataDirectory);
        var path = Path.Combine(root.RootPath, "templates", "test.html");
        Directory.CreateDirectory(Path.GetDirectoryName(path)!);
        await File.WriteAllTextAsync(path, "hello");
        var loader = new ThemeTemplateLoader(root, context.Config, new TemplateInterpreter(), new ClosureTemplateCompiler(), null, null, [new TestProvider("templates/test.html", "hello", themeId: "one")]);
        Assert.Equal("generated", (await loader.LoadAsync("templates/test.html", CancellationToken.None)).Engine);
        context.Config.Swap(new WebLogicConfig { Theme = new ThemeConfig { TemplateChangeCheckSeconds = 0, CompiledTemplateId = "two" } });
        Assert.Equal("closure", (await loader.LoadAsync("templates/test.html", CancellationToken.None)).Engine);
        context.Config.Swap(new WebLogicConfig { Theme = new ThemeConfig { TemplateChangeCheckSeconds = 0, CompiledTemplateId = "one" } });
        Assert.Equal("generated", (await loader.LoadAsync("templates/test.html", CancellationToken.None)).Engine);
    }

    private sealed record TestRoot(string RootPath) : IWebThemeRoot;

    private sealed class TestProvider(string path, string source, int formatVersion = WebCompiledTemplateFormat.CurrentVersion, string themeId = "") : IWebCompiledTemplateProvider
    {
        public string ThemeId => themeId;
        public int FormatVersion => formatVersion;
        public CompiledTemplate? Find(string normalizedPath, string sourceHash, string exactSourceHash)
        {
            if (path != normalizedPath || sourceHash != TemplateSourceHash.Compute(source) || exactSourceHash != TemplateSourceHash.ComputeExact(source))
                return null;
            var template = new ClosureTemplateCompiler().Compile(path, sourceHash, TemplateParser.Parse(source, path));
            return new CompiledTemplate(path, sourceHash, template.LayoutPath, template.Body, template.Sections, "generated");
        }
    }
}

