using System.Diagnostics;
using CL.WebLogic.Templates.Ast;
using CL.WebLogic.Templates.Escaping;
using CL.WebLogic.Templates.Parsing;

namespace CL.WebLogic.Tests.Templates;

/// <summary>
/// Parse-time context tracking: markup directives, branches, comments and raw-text elements
/// (security review H4, M2, L18, L19 and the scanner cap).
/// </summary>
public sealed class TemplateContextSecurityTests
{
    private static IEnumerable<TokenNode> Tokens(IEnumerable<TemplateNode> nodes)
    {
        foreach (var node in nodes)
        {
            switch (node)
            {
                case TokenNode token: yield return token; break;
                case IfNode ifNode:
                    foreach (var t in Tokens(ifNode.Branches.SelectMany(b => b.Body).Concat(ifNode.Else ?? []))) yield return t;
                    break;
                case ForeachNode loop:
                    foreach (var t in Tokens(loop.Body)) yield return t;
                    break;
            }
        }
    }

    private static TemplateEncodingContext LastContext(string source) =>
        Tokens(TemplateParser.Parse(source).Nodes).Last().Context;

    [Theory]
    // H4: partials and sections are parsed in element text, so they may only be written there.
    [InlineData("<script>window.cfg = {partial:partials/cfg};</script>")]
    [InlineData("<a href=\"{rendersection:back}\">Back</a>")]
    [InlineData("<div title=\"{partial:x}\"></div>")]
    [InlineData("<div {partial:x}></div>")]
    [InlineData("<style>{rendersection:css}</style>")]
    [InlineData("<!-- {partial:x} -->")]
    [InlineData("<textarea>{partial:x}</textarea>")]
    [InlineData("<a href=\"{section:x}/a{/section}\">x</a>")]
    [InlineData("{section:x}<a href=\"{/section}\">x</a>")]
    // M2: branches that leave the markup in different places.
    [InlineData("<a {if:model:isLink}href{else}title{/if}=\"{model:url}\">x</a>")]
    [InlineData("<a {if:model:isLink}href{/if}=\"{model:url}\">x</a>")]
    [InlineData("<a {ifnot:model:plain}href{elseif:model:t}title{else}id{/if}=\"{model:url}\">x</a>")]
    [InlineData("<a {switch:model:k}{case:a}href{/case}{default}title{/default}{/switch}=\"{model:url}\">x</a>")]
    [InlineData("<a {switch:model:k}{case:a}href{/case}{/switch}=\"{model:url}\">x</a>")]
    [InlineData("<script>var a = {if:model:x}'{/if}{model:v|json};</script>")]
    [InlineData("{if:model:x}<script>{/if}var a = {model:v};")]
    [InlineData("{foreach:model:xs}<a href=\"{/foreach}{model:url}\">x</a>")]
    [InlineData("<ul>{foreach:model:xs}<li title=\"{/foreach}\">x</li></ul>")]
    // M2: blocks and markup directives must be in element text, not in a comment.
    [InlineData("{block:x}<!--{/block}<script>var y = {model:v|json};</script>-->")]
    [InlineData("<!-- {block:x}{/block} -->")]
    [InlineData("<!-- {renderbody} -->")]
    [InlineData("<!-- {csrf} -->")]
    // L18: escapable raw text and raw text elements do not open comments or tags.
    [InlineData("<textarea><!--</textarea><script>var x = {model:v};</script><!-- -->")]
    [InlineData("<title><!--</title><script>var x = {model:v};</script>-->")]
    [InlineData("<!x <a title=\"><script>var a = {model:x};</script>\">")] // a bogus comment ends at the first '>'
    public void RejectsUnsafePositions(string source) =>
        Assert.Throws<TemplateParseException>(() => TemplateParser.Parse(source));

    [Theory]
    [InlineData("<div>{partial:x}</div>")]
    [InlineData("<html><head>{rendersection:head}</head><body>{renderbody}</body></html>")]
    [InlineData("<input type=\"checkbox\" {if:model:on}checked{/if} value=\"{model:v}\">")]
    [InlineData("<select>{foreach:model:xs}<option value=\"{item.v}\" {if:item.sel}selected{/if}>{item.t}</option>{/foreach}</select>")]
    [InlineData("<a class=\"{if:model:x}a{else}b{/if}\" href=\"{model:url}\">x</a>")]
    [InlineData("<div class=\"x\" {if:model:x}title=\"a\"{/if}>{model:y}</div>")]
    [InlineData("<a {if:model:x}class=\"on\" {/if}href=\"{model:url}\">x</a>")]
    [InlineData("<ul>{foreach:model:xs}<li>{item}</li>{empty}<li>none</li>{/foreach}</ul>{model:after}")]
    [InlineData("<script>var a = [{foreach:model:xs}{item|json},{/foreach}];</script>")]
    [InlineData("<p>{switch:model:k}{case:a}<b>a</b>{/case}{default}<i>d</i>{/default}{/switch}{model:x}</p>")]
    [InlineData("<input {if:model:x}checked{/if} {raw:model:attrs}>")] // raw values are written as-is anywhere
    [InlineData("{section:head}<meta name=\"x\" content=\"{model:t}\">{/section}<p>{model:x}</p>")]
    [InlineData("<!DOCTYPE html><html><body><p>{model:x}</p></body></html>")]
    [InlineData("<svg><title>{model:t}</title></svg>")]
    public void AcceptsSafeTemplates(string source) => TemplateParser.Parse(source);

    [Theory]
    // L18: "<!-->", "<!--->" and "--!>" end a comment, as in the HTML tokenizer.
    [InlineData("<!-->\n<a href=\"{model:url}\">x</a>", TemplateEncodingContext.UrlAttribute)]
    [InlineData("<!--->\n<a href=\"{model:url}\">x</a>", TemplateEncodingContext.UrlAttribute)]
    [InlineData("<!-- a --!><a href=\"{model:url}\">x</a>", TemplateEncodingContext.UrlAttribute)]
    [InlineData("<!-- a -{model:x}-><a href=\"{model:url}\">x</a>", TemplateEncodingContext.UrlAttribute)]
    [InlineData("<!---- {model:x} -->", TemplateEncodingContext.Comment)]
    [InlineData("<!--{model:x}-->", TemplateEncodingContext.Comment)]
    [InlineData("<noscript><!--</noscript><a href=\"{model:url}\">x</a>", TemplateEncodingContext.UrlAttribute)]
    [InlineData("<xmp><!--</xmp><a href=\"{model:url}\">x</a>", TemplateEncodingContext.UrlAttribute)]
    [InlineData("<iframe><!--</iframe><a href=\"{model:url}\">x</a>", TemplateEncodingContext.UrlAttribute)]
    [InlineData("<textarea>{model:x}</textarea>", TemplateEncodingContext.Html)]
    [InlineData("<title><a href=\"{model:x}\"></title>", TemplateEncodingContext.Html)]
    // L19: meta refresh content and SVG animation values are URLs.
    [InlineData("<meta http-equiv=\"refresh\" content=\"{model:u}\">", TemplateEncodingContext.UrlAttribute)]
    [InlineData("<meta content=\"{model:u}\" http-equiv=\"refresh\">", TemplateEncodingContext.UrlAttribute)]
    [InlineData("<meta name=\"description\" content=\"{model:d}\">", TemplateEncodingContext.Attribute)]
    [InlineData("<meta property=\"og:title\" content=\"{model:d}\">", TemplateEncodingContext.Attribute)]
    [InlineData("<svg><a><set attributeName=\"href\" to=\"{model:u}\"/></a></svg>", TemplateEncodingContext.UrlAttribute)]
    [InlineData("<svg><a><animate attributeName=\"href\" values=\"{model:u}\"/></a></svg>", TemplateEncodingContext.UrlAttribute)]
    [InlineData("<link rel=\"preload\" as=\"image\" imagesrcset=\"{model:u}\">", TemplateEncodingContext.UrlAttribute)]
    public void InfersContext(string source, TemplateEncodingContext expected) =>
        Assert.Equal(expected, LastContext(source));

    [Fact]
    public void ManyDivergingBranchesAreBounded()
    {
        var source = "<" + string.Concat(Enumerable.Range(0, 20).Select(i => $"{{if:model:x{i}}}a{{else}}b{{/if}}")) + ">";
        Assert.Throws<TemplateParseException>(() => TemplateParser.Parse(source));
    }

    [Fact]
    public void LongDirectiveCandidatesStayLiteral()
    {
        var longName = "{model:" + new string('a', 600) + "}";
        var document = TemplateParser.Parse("<p>" + longName + "</p>");
        Assert.Empty(Tokens(document.Nodes));

        // Every '{' used to scan to the end of the line: quadratic on one long line.
        var watch = Stopwatch.StartNew();
        TemplateParser.Parse(new string('{', 200_000));
        Assert.True(watch.Elapsed < TimeSpan.FromSeconds(5), $"Parsing took {watch.Elapsed}.");
    }
}
