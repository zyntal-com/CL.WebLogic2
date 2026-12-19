using System.Security.Claims;
using CL.WebLogic.Templates.Parsing;
using CL.WebLogic.Templates.Rendering;
using CL.WebLogic.Testing.Services;
using Microsoft.AspNetCore.Http;

namespace CL.WebLogic.Tests.Templates;

/// <summary>{extends}/{block}/{parent} and and/or/not conditions; every case runs on both engines.</summary>
public sealed class TemplateInheritanceTests
{
    public static TheoryData<string> Engines => ["closure", "interpreter"];

    private static TemplateTestRenderer Renderer(string engine) =>
        new(engine == "closure" ? new ClosureTemplateCompiler() : new TemplateInterpreter());

    private static Dictionary<string, object?> Model(params (string Key, object? Value)[] values) =>
        values.ToDictionary(v => v.Key, v => v.Value, StringComparer.OrdinalIgnoreCase);

    [Theory, MemberData(nameof(Engines))]
    public async Task And_or_not_combine_with_and_binding_tighter(string engine)
    {
        var http = new DefaultHttpContext
        {
            User = new ClaimsPrincipal(new ClaimsIdentity([new Claim(ClaimTypes.Role, "editor")], "test"))
        };
        var html = await Renderer(engine).RenderSourceAsync(
            "{if:auth and model:n gt 5}A{/if}" +
            "{if:group:admin or model:n gt 5 and model:flag}B{/if}" +
            "{if:not model:flag}C{/if}" +
            "{if:not auth or group:editor}D{/if}" +
            "{if:model:s eq 'a b' and not group:admin}E{/if}" +
            "{if:group:admin or group:x}F{/if}",
            Model(("n", 7), ("flag", false), ("s", "a b")), http);

        Assert.Equal("ACDE", html);
    }

    [Theory]
    [InlineData("{if:auth and}x{/if}")]
    [InlineData("{if:or auth}x{/if}")]
    [InlineData("{if:not}x{/if}")]
    [InlineData("{if:auth and nope:x}x{/if}")]
    public void Incomplete_conditions_do_not_parse(string source) =>
        Assert.Throws<TemplateParseException>(() => TemplateParser.Parse(source));

    [Theory, MemberData(nameof(Engines))]
    public async Task A_child_replaces_blocks_and_can_write_the_parent_content(string engine)
    {
        var renderer = Renderer(engine);
        renderer.Templates.Add("layouts/site", "<html>{renderbody}{rendersection:foot}</html>");
        renderer.Templates.Add("templates/base", "{layout:layouts/site}<h1>{block:title}Base{/block}</h1><main>{block:main}<p>base</p>{block:aside}<i>aside</i>{/block}{/block}</main>{section:foot}base-foot{/section}");
        renderer.Templates.Add("templates/mid", "{extends:templates/base}{block:title}{parent} / Mid{/block}{block:aside}<b>{model:who}</b>{/block}");
        renderer.Templates.Add("templates/page", "{extends:templates/mid}\n{block:title}Page ({parent}){/block}\n{section:foot}page-foot{/section}");

        Assert.Equal("<html><h1>Base</h1><main><p>base</p><i>aside</i></main>base-foot</html>", await renderer.RenderAsync("templates/base"));
        Assert.Equal("<html><h1>Base / Mid</h1><main><p>base</p><b>&lt;x&gt;</b></main>base-foot</html>", await renderer.RenderAsync("templates/mid", Model(("who", "<x>"))));
        Assert.Equal("<html><h1>Page (Base / Mid)</h1><main><p>base</p><b>&lt;x&gt;</b></main>page-foot</html>", await renderer.RenderAsync("templates/page", Model(("who", "<x>"))));
    }

    [Theory, MemberData(nameof(Engines))]
    public async Task Changing_a_parent_changes_its_children(string engine)
    {
        var renderer = Renderer(engine);
        renderer.Templates.Add("templates/base", "[{block:a}one{/block}]");
        renderer.Templates.Add("templates/child", "{extends:templates/base}{block:a}{parent}+{/block}");
        Assert.Equal("[one+]", await renderer.RenderAsync("templates/child"));

        renderer.Templates.Add("templates/base", "({block:a}two{/block})");
        Assert.Equal("(two+)", await renderer.RenderAsync("templates/child"));
    }

    [Theory]
    [InlineData("{extends:templates/base}{block:missing}x{/block}", "replaces nothing")]
    [InlineData("{extends:templates/loop}", "cycle")]
    [InlineData("{extends:templates/nope}", "does not exist")]
    public async Task Broken_chains_name_the_problem(string source, string message)
    {
        var renderer = Renderer("closure");
        renderer.Templates.Add("templates/base", "{block:a}x{/block}");
        renderer.Templates.Add("templates/loop", "{extends:templates/loop2}");
        renderer.Templates.Add("templates/loop2", "{extends:templates/loop}");
        renderer.Templates.Add("templates/child", source);
        var error = await Assert.ThrowsAnyAsync<Exception>(() => renderer.RenderAsync("templates/child"));
        Assert.Contains(message, error.ToString(), StringComparison.OrdinalIgnoreCase);
    }

    [Theory]
    [InlineData("{extends:x}<p>loose</p>{block:a}x{/block}", "only contain")]
    [InlineData("{block:a}{parent}{/block}", "{parent} only works")]
    [InlineData("{extends:x}{parent}", "{parent} only works")]
    [InlineData("{foreach:model:rows}{block:a}x{/block}{/foreach}", "top level")]
    [InlineData("{if:auth}{block:a}x{/block}{/if}", "top level")]
    [InlineData("{block:a}x{/block}{block:a}y{/block}", "defined twice")]
    [InlineData("<a title=\"{block:a}x{/block}\">", "")]
    [InlineData("{block:a}<a title=\"x{/block}\">", "")]
    [InlineData("{block:1a}x{/block}", "must start with a letter")]
    [InlineData("{extends:x}{layout:y}", "layout")]
    public void Unsafe_or_ambiguous_blocks_do_not_parse(string source, string message)
    {
        var error = Assert.Throws<TemplateParseException>(() => TemplateParser.Parse(source, "templates/t.html"));
        Assert.Contains(message, error.Message, StringComparison.Ordinal);
    }

    [Theory, MemberData(nameof(Engines))]
    public async Task Theme_settings_render_from_the_theme_scope(string engine)
    {
        var renderer = Renderer(engine);
        renderer.Globals["theme"] = new Dictionary<string, object?> { ["brand"] = "A&B", ["dark"] = true };
        renderer.Globals["weblogic.theme_css"] = ":root{--theme-brand:#fff;}";
        var html = await renderer.RenderSourceAsync("<head>{theme_css}</head><p>{theme:brand}</p>{if:theme:dark}dark{/if}");
        Assert.Equal("<head><style>:root{--theme-brand:#fff;}</style></head><p>A&amp;B</p>dark", html);
    }
}
