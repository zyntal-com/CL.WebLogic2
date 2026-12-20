using CL.WebLogic.Configuration.Models;
using CL.WebLogic.Templates.Rendering;
using CL.WebLogic.Testing.Services;
using CL.WebLogic.Theming.Models;
using CL.WebLogic.Theming.Services;
using Microsoft.AspNetCore.Http;

namespace CL.WebLogic.Tests.Theming;

public sealed class ThemeChainTests : IDisposable
{
    private readonly string _themes = Directory.CreateTempSubdirectory("wl-themes-").FullName;

    public void Dispose() => Directory.Delete(_themes, recursive: true);

    private string Write(string relative, string content)
    {
        var path = Path.Combine(_themes, relative.Replace('/', Path.DirectorySeparatorChar));
        Directory.CreateDirectory(Path.GetDirectoryName(path)!);
        File.WriteAllText(path, content);
        return path;
    }

    private string Folder(string name) => Path.Combine(_themes, name);

    private sealed record TestRoot(string RootPath) : IWebThemeRoot;

    [Fact]
    public async Task A_child_theme_overrides_templates_assets_and_texts_and_inherits_the_rest()
    {
        Write("base/theme.json", """{ "name": "Base" }""");
        Write("base/templates/home.html", "<h1>{block:title}Base home{/block}</h1>{partial:partials/card}");
        Write("base/partials/card.html", "<div>base card</div>");
        Write("base/assets/site.css", "base");
        Write("base/assets/logo.svg", "<svg/>");
        Write("base/locales/en.json", """{ "hello": "Hello", "bye": "Bye" }""");
        Write("child/theme.json", """{ "name": "Child", "parent": "base" }""");
        Write("child/templates/home.html", "{extends:parent}{block:title}Child home{/block}");
        Write("child/assets/site.css", "child");
        Write("child/locales/en.json", """{ "hello": "Hi" }""");

        using var context = new FakeWebLogicContext(new WebLogicConfig());
        var root = new TestRoot(Folder("child"));
        var loader = new ThemeTemplateLoader(root, context.Config, new TemplateInterpreter(), new ClosureTemplateCompiler());
        var html = await RenderAsync(loader, "templates/home.html");
        Assert.Equal("<h1>Child home</h1><div>base card</div>", html);

        var assets = new ThemeAssetResolver(root, context.Config);
        Assert.True(assets.TryResolve("site.css", out var css));
        Assert.Equal("child", File.ReadAllText(css.FullName));
        Assert.True(assets.TryResolve("logo.svg", out var logo));
        Assert.StartsWith(Folder("base"), logo.FullName, StringComparison.OrdinalIgnoreCase);

        var texts = new CL.WebLogic.Localization.Services.ThemeJsonTextResources(root, context.Config, context);
        Assert.Equal("Hi", texts.GetText("en", "hello"));
        Assert.Equal("Bye", texts.GetText("en", "bye"));
    }

    [Fact]
    public async Task Editing_a_parent_template_reaches_the_cached_child()
    {
        Write("base/templates/home.html", "[{block:a}one{/block}]");
        Write("child/theme.json", """{ "parent": "base" }""");
        Write("child/templates/home.html", "{extends:parent}{block:a}{parent}+{/block}");
        using var context = new FakeWebLogicContext(new WebLogicConfig { Theme = new ThemeConfig { TemplateChangeCheckSeconds = 1 } });
        var time = new ManualTimeProvider(DateTimeOffset.UtcNow);
        var loader = new ThemeTemplateLoader(new TestRoot(Folder("child")), context.Config, new TemplateInterpreter(), new ClosureTemplateCompiler(), time);
        Assert.Equal("[one+]", await RenderAsync(loader, "templates/home.html"));

        var parent = Write("base/templates/home.html", "({block:a}two{/block})");
        File.SetLastWriteTimeUtc(parent, DateTime.UtcNow.AddMinutes(1));
        time.Advance(TimeSpan.FromSeconds(2));
        Assert.Equal("(two+)", await RenderAsync(loader, "templates/home.html"));
    }

    [Fact]
    public void Broken_chains_are_refused_with_a_reason()
    {
        Write("a/theme.json", """{ "parent": "b" }""");
        Write("b/theme.json", """{ "parent": "a" }""");
        Assert.Contains("cycle", Assert.Throws<InvalidDataException>(() => WebThemeLayerLoader.Load(Folder("a"))).Message);

        Write("c/theme.json", """{ "parent": "missing" }""");
        Assert.Contains("does not exist", Assert.Throws<InvalidDataException>(() => WebThemeLayerLoader.Load(Folder("c"))).Message);

        Write("d/theme.json", """{ "parent": "../escape" }""");
        Assert.Contains("folder next to", Assert.Throws<InvalidDataException>(() => WebThemeLayerLoader.Load(Folder("d"))).Message);

        for (var i = 0; i < WebThemeLayerLoader.MaxDepth + 1; i++)
            Write($"deep{i}/theme.json", i == WebThemeLayerLoader.MaxDepth ? "{}" : $$"""{ "parent": "deep{{i + 1}}" }""");
        Assert.Contains("layers", Assert.Throws<InvalidDataException>(() => WebThemeLayerLoader.Load(Folder("deep0"))).Message);
    }

    [Theory]
    [InlineData("""{ "settings": { "c": { "type": "color", "default": "red" } } }""", "not a valid color")]
    [InlineData("""{ "settings": { "c": { "type": "script", "default": "x" } } }""", "unknown type")]
    [InlineData("""{ "settings": { "c": { "type": "choice", "default": "a" } } }""", "without 'choices'")]
    [InlineData("""{ "settings": { "1c": { "type": "text", "default": "a" } } }""", "must start with a letter")]
    [InlineData("""{ "settings": { "c": { "type": "length" } } }""", "needs a 'default'")]
    public void Invalid_manifests_are_refused(string json, string message) =>
        Assert.Contains(message, Assert.Throws<InvalidDataException>(() => WebThemeManifestReader.Parse(json)).Message);

    [Theory]
    [InlineData(WebThemeSettingType.Color, "#0d6efd", true)]
    [InlineData(WebThemeSettingType.Color, "#0d6efd;}body{display:none", false)]
    [InlineData(WebThemeSettingType.Color, "red", false)]
    [InlineData(WebThemeSettingType.Length, "1.5rem", true)]
    [InlineData(WebThemeSettingType.Length, "calc(1px)", false)]
    [InlineData(WebThemeSettingType.Number, "-2.5", true)]
    [InlineData(WebThemeSettingType.Font, "Inter, system-ui, sans-serif", true)]
    [InlineData(WebThemeSettingType.Font, "x;}</style><script>", false)]
    [InlineData(WebThemeSettingType.Font, "'Comic Sans'", false)]
    [InlineData(WebThemeSettingType.Url, "/assets/logo.svg", true)]
    [InlineData(WebThemeSettingType.Url, "https://cdn.example.com/a.png", true)]
    [InlineData(WebThemeSettingType.Url, "javascript:alert(1)", false)]
    [InlineData(WebThemeSettingType.Url, "//evil.example/x", false)]
    [InlineData(WebThemeSettingType.Url, "http://cdn.example.com/a.png", false)]
    [InlineData(WebThemeSettingType.Boolean, "true", true)]
    [InlineData(WebThemeSettingType.Boolean, "yes", false)]
    public void Setting_values_must_match_their_type(WebThemeSettingType type, string value, bool valid) =>
        Assert.Equal(valid, WebThemeSettingValues.IsValid(new WebThemeSettingDefinition { Type = type }, value));

    [Fact]
    public void Configured_values_apply_and_invalid_ones_fall_back_to_the_default()
    {
        Write("base/theme.json", """{ "settings": { "primaryColor": { "type": "color", "default": "#111111" }, "radius": { "type": "length", "default": "4px" }, "logo": { "type": "url", "default": "/assets/logo.svg" } } }""");
        Write("child/theme.json", """{ "parent": "base", "settings": { "radius": { "type": "length", "default": "8px" }, "dark": { "type": "boolean", "default": "false" } } }""");
        var layers = WebThemeLayerLoader.Load(Folder("child"));

        var snapshot = WebThemeSettings.Build(layers.Settings, new Dictionary<string, string>
        {
            ["primaryColor"] = "#ff0000;}*{display:none",
            ["dark"] = "true",
            ["unknown"] = "x"
        });

        Assert.Equal("#111111", snapshot.Values["primaryColor"]);
        Assert.Equal("8px", snapshot.Values["radius"]);
        Assert.Equal(true, snapshot.Values["dark"]);
        Assert.Equal(["primaryColor", "unknown"], snapshot.Refused);
        Assert.Equal(":root{--theme-primary-color:#111111;--theme-radius:8px;}", snapshot.Css);
    }

    [Fact]
    public void A_selector_picks_a_sibling_theme_and_bad_names_are_ignored()
    {
        Write("main/theme.json", "{}");
        Write("other/theme.json", """{ "parent": "main" }""");
        using var context = new FakeWebLogicContext(new WebLogicConfig());
        var chain = new WebThemeChain(context.Config);
        var root = new TestRoot(Folder("main"));

        var http = new DefaultHttpContext();
        Assert.Equal(Folder("other"), new WebActiveTheme(root, chain, [new FixedSelector("other")]).For(http).RootPath, ignoreCase: true);
        Assert.Equal(Folder("main"), new WebActiveTheme(root, chain, [new FixedSelector("../other")]).For(new DefaultHttpContext()).RootPath, ignoreCase: true);
        Assert.Equal(Folder("main"), new WebActiveTheme(root, chain, [new FixedSelector("missing")]).For(new DefaultHttpContext()).RootPath, ignoreCase: true);
    }

    [Fact]
    public async Task Compiled_templates_with_extends_are_found_by_the_chain_hash()
    {
        using var context = new FakeWebLogicContext(new WebLogicConfig());
        var root = new TestRoot(Path.Combine(AppContext.BaseDirectory, "Templates", "Golden", "theme"));
        var loader = new ThemeTemplateLoader(root, context.Config, new TemplateInterpreter(), new ClosureTemplateCompiler(), null, null, [new CL.WebLogic.Generated.WebCompiledTemplates()]);
        Assert.Equal("generated", (await loader.LoadAsync("templates/inheritance.html", CancellationToken.None)).Engine);
    }

    [Fact]
    public void The_checker_reports_broken_chains_and_blocks_that_replace_nothing()
    {
        Write("base/templates/home.html", "{block:title}x{/block}");
        Write("child/theme.json", """{ "parent": "base" }""");
        Write("child/templates/home.html", "{extends:parent}{block:titel}typo{/block}");
        Write("child/templates/about.html", "{extends:templates/missing}");
        Write("child/templates/ok.html", "{extends:parent}");
        Write("child/templates/bad.html", "<p onclick=\"{model:x}\">");

        var issues = WebThemeChecker.Check(Folder("child"));

        Assert.Contains(issues, i => i.File == "templates/home.html" && i.Message.Contains("replaces nothing", StringComparison.Ordinal));
        Assert.Contains(issues, i => i.File == "templates/about.html" && i.Message.Contains("does not exist", StringComparison.Ordinal));
        Assert.Contains(issues, i => i.File == "templates/ok.html" && i.Message.Contains("no parent theme", StringComparison.Ordinal));
        Assert.Contains(issues, i => i.File == "templates/bad.html");

        Write("broken/theme.json", """{ "parent": "nowhere" }""");
        Assert.Contains(WebThemeChecker.Check(Folder("broken")), i => i.File == "theme.json");
    }

    [Fact]
    public async Task Sibling_themes_differing_only_in_case_never_share_cache_entries() // L26
    {
        Write("Shop/templates/home.html", "upper");
        Write("Shop/locales/en.json", """{ "hello": "upper" }""");
        Write("shop/templates/home.html", "lower");
        Write("shop/locales/en.json", """{ "hello": "lower" }""");
        if (File.ReadAllText(Path.Combine(Folder("Shop"), "templates", "home.html")) != "upper")
            return; // a case-insensitive file system (Windows, macOS): one folder, nothing to tell apart

        using var context = new FakeWebLogicContext(new WebLogicConfig { Theme = new ThemeConfig { TemplateChangeCheckSeconds = 0 } });
        var root = new MovableRoot { RootPath = Folder("Shop") };
        var loader = new ThemeTemplateLoader(root, context.Config, new TemplateInterpreter(), new ClosureTemplateCompiler());
        var texts = new CL.WebLogic.Localization.Services.ThemeJsonTextResources(root, context.Config, context);
        Assert.Equal("upper", await RenderAsync(loader, "templates/home.html"));
        Assert.Equal("upper", texts.GetText("en", "hello"));

        root.RootPath = Folder("shop");
        Assert.Equal("lower", await RenderAsync(loader, "templates/home.html"));
        Assert.Equal("lower", texts.GetText("en", "hello"));
    }

    private sealed class MovableRoot : IWebThemeRoot
    {
        public string RootPath { get; set; } = "";
    }

    private sealed class FixedSelector(string name) : IWebThemeSelector
    {
        public string? SelectTheme(HttpContext context) => name;
    }

    private static Task<string> RenderAsync(ThemeTemplateLoader loader, string path) =>
        new TemplateTestRenderer { Loader = loader }.RenderAsync(path);
}
