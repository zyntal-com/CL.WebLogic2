using CL.WebLogic.Templates.Parsing;
using CL.WebLogic.Templates.Rendering;
using CL.WebLogic.Testing.Services;
using Microsoft.AspNetCore.Http;

namespace CL.WebLogic.Tests.Templates;

/// <summary>Rendering side of the security review fixes (H4, L18, L19, L21); every case runs on both engines.</summary>
public sealed class TemplateUrlAndCommentRenderingTests
{
    public static TheoryData<string> Engines => ["closure", "interpreter"];

    private static TemplateTestRenderer Renderer(string engine) =>
        new(engine == "closure" ? new ClosureTemplateCompiler() : new TemplateInterpreter());

    private static Dictionary<string, object?> Model(params (string Key, object? Value)[] values) =>
        values.ToDictionary(v => v.Key, v => v.Value, StringComparer.OrdinalIgnoreCase);

    [Theory]
    [InlineData("/evil.example/x", "<script src=\"/%2Fevil.example/x.js\"></script>")]
    [InlineData("\\evil.example/x", "<script src=\"/%5Cevil.example/x.js\"></script>")]
    [InlineData("\t/evil.example/x", "<script src=\"/%2Fevil.example/x.js\"></script>")]
    [InlineData("app", "<script src=\"/app.js\"></script>")]
    [InlineData("js/app", "<script src=\"/js/app.js\"></script>")]
    public async Task UrlValueAfterASlashCannotStartAnotherHost(string value, string expected)
    {
        foreach (var engine in new[] { "closure", "interpreter" })
        {
            var html = await Renderer(engine).RenderSourceAsync("<script src=\"/{model:x}.js\"></script>", Model(("x", value)), new DefaultHttpContext());
            Assert.Equal(expected, System.Text.RegularExpressions.Regex.Replace(html, " nonce=\"[^\"]*\"", string.Empty));
        }
    }

    [Theory, MemberData(nameof(Engines))]
    public async Task UrlValuesKeepPathSegmentsAndStartPositions(string engine)
    {
        var html = await Renderer(engine).RenderSourceAsync(
            "<a href=\"/products/{model:slug}\">p</a><a href=\"{model:start}\">s</a><a href=\"{model:a}{model:b}\">c</a><img src=\"/i/{model:img}\">",
            Model(("slug", "shoes/red"), ("start", "/about"), ("a", "/"), ("b", "/evil.example"), ("img", "/x.png")));
        Assert.Equal(
            "<a href=\"/products/shoes/red\">p</a><a href=\"/about\">s</a><a href=\"/%2Fevil.example\">c</a><img src=\"/i/%2Fx.png\">",
            html);
    }

    [Theory, MemberData(nameof(Engines))]
    public async Task MetaRefreshAndSvgAnimationValuesAreSchemeChecked(string engine)
    {
        var html = await Renderer(engine).RenderSourceAsync(
            "<meta http-equiv=\"refresh\" content=\"{model:u}\"><meta name=\"description\" content=\"{model:d}\"><svg><a><set attributeName=\"href\" to=\"{model:j}\"/></a></svg>",
            Model(("u", "0;url=javascript:alert(1)"), ("d", "Shoes: red"), ("j", "javascript:alert(1)")));
        Assert.Equal(
            "<meta http-equiv=\"refresh\" content=\"about:blank#blocked\"><meta name=\"description\" content=\"Shoes: red\"><svg><a><set attributeName=\"href\" to=\"about:blank#blocked\"/></a></svg>",
            html);
    }

    [Theory, MemberData(nameof(Engines))]
    public async Task CommentValuesCannotEndTheComment(string engine)
    {
        var html = await Renderer(engine).RenderSourceAsync("<!-- {model:v} --><!--{model:e}-->", Model(("v", "--><b>x</b><!--"), ("e", "")));
        Assert.Equal("<!-- &#x2D;&#x2D;&gt;&lt;b&gt;x&lt;/b&gt;&lt;!&#x2D;&#x2D; --><!---->", html);
    }

    [Theory, MemberData(nameof(Engines))]
    public async Task PhantomCommentNoLongerHidesAnAttribute(string engine)
    {
        var html = await Renderer(engine).RenderSourceAsync("<!-->\n<a href=\"{model:url}\">x</a>", Model(("url", "javascript:alert(document.domain)")));
        Assert.Equal("<!-->\n<a href=\"about:blank#blocked\">x</a>", html);
    }

    [Fact]
    public async Task PartialInsideScriptIsAParseError() // security review H4
    {
        var renderer = new TemplateTestRenderer();
        renderer.Templates.Add("partials/cfg", "{ \"count\": {model:count} }");
        await Assert.ThrowsAsync<TemplateParseException>(() =>
            renderer.RenderSourceAsync("<script>window.cfg = {partial:partials/cfg};</script>", Model(("count", "alert(document.domain)")), new DefaultHttpContext()));
    }

    [Fact]
    public async Task RenderSectionInsideUrlIsAParseError() // security review H4
    {
        var renderer = new TemplateTestRenderer();
        renderer.Templates.Add("layouts/main", "<a href=\"{rendersection:back}\">Back</a>{renderbody}");
        renderer.Templates.Add("templates/page", "{layout:layouts/main}{section:back}{query:back}{/section}<p>hi</p>");
        await Assert.ThrowsAsync<TemplateParseException>(() => renderer.RenderAsync("templates/page", null, new DefaultHttpContext()));
    }

    [Theory, MemberData(nameof(Engines))]
    public async Task UserContentMarkdownAddsRelAndDropsImages(string engine) // security review L21
    {
        var html = await Renderer(engine).RenderSourceAsync(
            "{model:md|markdown_ugc}", Model(("md", "[x](https://spam.example) ![t](https://tracker.example/p.png)")));
        Assert.Equal("<p><a href=\"https://spam.example\" rel=\"nofollow ugc noopener noreferrer\">x</a> t</p>", html);
    }

    [Theory, MemberData(nameof(Engines))]
    public async Task CheckboxBranchStillRenders(string engine) // security review M2: converging branches stay valid
    {
        var html = await Renderer(engine).RenderSourceAsync(
            "<input type=\"checkbox\" {if:model:on}checked{/if} value=\"{model:v}\">", Model(("on", true), ("v", "a\"b")));
        Assert.Equal("<input type=\"checkbox\" checked value=\"a&quot;b\">", html);
    }
}
