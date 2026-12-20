using CL.WebLogic.Configuration.Models;
using CL.WebLogic.Templates.Rendering;
using CL.WebLogic.Testing.Services;
using CL.WebLogic.Theming.Events;
using CL.WebLogic.Theming.Services;
using Microsoft.Extensions.FileProviders;
using Microsoft.Extensions.Hosting;

namespace CL.WebLogic.Tests.Theming;

public sealed class ThemeSyncServiceTests
{
    [Fact]
    public async Task RemoteSource_SwitchesThemeRoot_AndPublishesEvent()
    {
        using var context = new FakeWebLogicContext(new WebLogicConfig { Theme = new ThemeConfig { Source = ThemeSourceKind.Git, RepositoryUrl = "https://x.test/t.git" } });
        var synced = Path.Combine(context.DataDirectory, "themes", "synced");
        var environment = new FakeEnvironment(context.DataDirectory);
        var root = new WebThemeRoot(context.Config, environment);
        var loader = new ThemeTemplateLoader(root, context.Config, new TemplateInterpreter(), new ClosureTemplateCompiler());
        ThemeSyncedEvent? published = null;
        context.Events.Subscribe<ThemeSyncedEvent>(e => published = e);

        using var service = new ThemeSyncService([new LocalThemeSource(environment), new FakeSource(ThemeSourceKind.Git, synced)], root, context.Config, loader, context);
        await service.StartAsync(CancellationToken.None);

        Assert.Equal(Path.GetFullPath(synced), root.RootPath);
        Assert.Equal("Git", published?.Source);
        Assert.NotNull(service.LastSyncedAt);
    }

    [Fact]
    public async Task MissingSource_FailsStartup()
    {
        using var context = new FakeWebLogicContext(new WebLogicConfig { Theme = new ThemeConfig { Source = ThemeSourceKind.Storage } });
        var environment = new FakeEnvironment(context.DataDirectory);
        var root = new WebThemeRoot(context.Config, environment);
        var loader = new ThemeTemplateLoader(root, context.Config, new TemplateInterpreter(), new ClosureTemplateCompiler());

        using var service = new ThemeSyncService([new LocalThemeSource(environment)], root, context.Config, loader, context);

        await Assert.ThrowsAsync<InvalidOperationException>(() => service.StartAsync(CancellationToken.None));
    }

    [Fact]
    public async Task A_sync_drops_every_theme_cache_even_when_files_are_never_rechecked() // L25
    {
        using var context = new FakeWebLogicContext(new WebLogicConfig { Theme = new ThemeConfig { TemplateChangeCheckSeconds = 0 } });
        var folder = Path.Combine(context.DataDirectory, "themes", "main");
        void Write(string relative, string content)
        {
            var path = Path.Combine(folder, relative.Replace('/', Path.DirectorySeparatorChar));
            Directory.CreateDirectory(Path.GetDirectoryName(path)!);
            File.WriteAllText(path, content);
        }
        Write("theme.json", """{ "name": "Main" }""");
        Write("assets/site.css", "a");
        Write("locales/en.json", """{ "hello": "Hello" }""");

        var root = new TestRoot(folder);
        var chain = new WebThemeChain(context.Config);
        var theme = new WebActiveTheme(root, chain, []);
        var loader = new ThemeTemplateLoader(theme, context.Config, new TemplateInterpreter(), new ClosureTemplateCompiler(), null, null, []);
        var assets = new ThemeAssetResolver(theme, context.Config, null);
        var urls = new ThemeAssetUrlResolver(assets, context.Config);
        var texts = new CL.WebLogic.Localization.Services.ThemeJsonTextResources(theme, context.Config, context, null);
        var before = (Url: urls.GetUrl("site.css"), Text: texts.GetText("en", "hello"), Name: theme.Current.Manifests[0].Name);

        Write("assets/site.css", "a longer file");
        Write("locales/en.json", """{ "hello": "Hi there" }""");
        Write("theme.json", """{ "name": "Main v2" }""");
        Assert.Equal(before, (urls.GetUrl("site.css"), texts.GetText("en", "hello"), theme.Current.Manifests[0].Name)); // never rechecked

        using var service = new ThemeSyncService([new FakeSource(ThemeSourceKind.Local, folder)], root, context.Config, loader, context, [chain, assets, urls, texts]);
        await service.RefreshAsync(CancellationToken.None);

        Assert.NotEqual(before.Url, urls.GetUrl("site.css"));
        Assert.Equal("Hi there", texts.GetText("en", "hello"));
        Assert.Equal("Main v2", theme.Current.Manifests[0].Name);
    }

    private sealed record TestRoot(string RootPath) : IWebThemeRoot;

    [Theory]
    [InlineData("", "weblogic-theme", "")]
    [InlineData("https://x.test/t.git", "../escape", "")]
    [InlineData("https://x.test/t.git", "ok", "../../etc")]
    public void GitConfig_IsValidated(string url, string id, string subPath)
    {
        var config = new WebLogicConfig { Theme = new ThemeConfig { Source = ThemeSourceKind.Git, RepositoryUrl = url, RepositoryId = id, ThemeSubPath = subPath } };
        Assert.False(config.Validate().IsValid);
    }

    private sealed class FakeSource(ThemeSourceKind kind, string path) : IWebThemeSource
    {
        public ThemeSourceKind Kind => kind;

        public Task<string> SyncAsync(ThemeConfig config, CancellationToken cancellationToken) => Task.FromResult(path);
    }

    private sealed class FakeEnvironment(string contentRoot) : IHostEnvironment
    {
        public string EnvironmentName { get; set; } = "Development";

        public string ApplicationName { get; set; } = "tests";

        public string ContentRootPath { get; set; } = contentRoot;

        public IFileProvider ContentRootFileProvider { get; set; } = new NullFileProvider();
    }
}
