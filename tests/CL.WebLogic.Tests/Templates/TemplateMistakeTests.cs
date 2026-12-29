using CL.WebLogic.Templates.Parsing;
using CL.WebLogic.Templates.Rendering;
using CL.WebLogic.Testing.Services;

namespace CL.WebLogic.Tests.Templates;

/// <summary>Template mistakes must be errors with a hint, and everything that only looks like one must stay.</summary>
public sealed class TemplateMistakeTests
{
    public static TheoryData<string> Engines => ["closure", "interpreter"];

    private static string Error(string source) =>
        Assert.Throws<TemplateParseException>(() => TemplateParser.Parse(source)).Message;

    [Theory, MemberData(nameof(Engines))]
    public async Task BareAliasAndItemAreTheWholeItem(string engine)
    {
        var renderer = new TemplateTestRenderer(engine == "closure" ? new ClosureTemplateCompiler() : new TemplateInterpreter());
        renderer.Templates.Add("partials/p", "{param:x}");
        renderer.Templates.Add("partials/q", "{partial:/partials/p x=item}");
        var model = new Dictionary<string, object?> { ["rows"] = new[] { "a", "b" }, ["r"] = "model-r" };

        Assert.Equal("aaaaaa;bbbbbb;", await renderer.RenderSourceAsync(
            "{foreach:model:rows as r}{partial:partials/p x=r}{partial:partials/p x=item}{partial:partials/q}"
            + "{if:r eq a}{r}{r}{r}{else}{r}{r}{r}{/if};{/foreach}", model));
        Assert.Equal("yes|a|model-r", await renderer.RenderSourceAsync(
            "{foreach:model:rows as r}{if:loop:first}{if:item}yes{/if}|{switch:r}{case:a}a{/case}{/switch}|{model:r}{/if}{/foreach}", model));
    }

    [Theory, MemberData(nameof(Engines))]
    public async Task ModelValueCalledItemStillWins(string engine)
    {
        var renderer = new TemplateTestRenderer(engine == "closure" ? new ClosureTemplateCompiler() : new TemplateInterpreter());
        renderer.Templates.Add("partials/p", "{param:x}");
        var model = new Dictionary<string, object?> { ["rows"] = new[] { "a" }, ["item"] = "mine" };

        Assert.Equal("mine mine", await renderer.RenderSourceAsync(
            "{partial:partials/p x=item} {foreach:model:rows}{partial:partials/p x=item}{/foreach}", model));
    }

    [Theory, MemberData(nameof(Engines))]
    public async Task EmptyBranchDoesNotSeeTheAlias(string engine)
    {
        var renderer = new TemplateTestRenderer(engine == "closure" ? new ClosureTemplateCompiler() : new TemplateInterpreter());
        renderer.Templates.Add("partials/p", "{param:x}");
        var model = new Dictionary<string, object?> { ["rows"] = Array.Empty<string>(), ["room"] = "attic" };

        Assert.Equal("yes attic", await renderer.RenderSourceAsync(
            "{foreach:model:rows as room}x{empty}{if:room}yes{/if} {partial:partials/p x=room}{/foreach}", model));
    }

    [Theory]
    [InlineData("<p>\n  {if:model:a}x", "Missing {/if}: {if:model:a} on line 2 is never closed.")]
    [InlineData("{ifnot:auth}x", "Missing {/ifnot}: {ifnot:auth} on line 1")]
    [InlineData("{switch:model:a}{case:1}x", "Missing {/switch}: {switch:model:a}")]
    [InlineData("{section:s}x", "Missing {/section}: {section:s}")]
    [InlineData("{if:model:a}\n{foreach:model:b}x{/if}", "Unexpected {/if}: expected {/foreach} to close {foreach:model:b} on line 2.")]
    [InlineData("x{/if}", "Unexpected {/if}: no block is open here.")]
    [InlineData("{if:model:a}x\n{end}", "Line 2 has {end}, which is not a tag")]
    [InlineData("{if model:a}x{/if}", "Line 1 has {if model:a}")]
    [InlineData("{foreach:model:a}x{else}y{/foreach}", "handled by {empty}")]
    [InlineData("{foreach:model:a}x{empty}y{empty}z{/foreach}", "{empty} is written twice")]
    [InlineData("{switch:model:a}{default}x{default}y{/switch}", "{default} is written twice")]
    [InlineData("{if:auth}a{else}b{elseif:auth}c{/if}", "can't follow {else}")]
    [InlineData("{if:auth}A{else if:model:b}B{/if}", "Write {elseif:model:b}.")]
    [InlineData("{if:auth}A{elif model:b}B{/if}", "Write {elseif:model:b}.")]
    [InlineData("{if:auth}A{elseif model:b}B{/if}", "Write {elseif:model:b}.")]
    [InlineData("<p class=\"{if:auth}a{ else }b{/if}\">", "Write {else}.")]
    [InlineData("{foreach:model:a}x{ empty }y{/foreach}", "Write {empty}.")]
    [InlineData("{if:auth}a{/if }", "Write {/if}.")]
    [InlineData("{if:auth}a{/endif}", "is not a closing tag")]
    [InlineData("<!-- c -->{layout:layouts/main}", "first thing in a template")]
    [InlineData("{partial:partials/card\n a=\"1\"}", "no closing '}' on the same line")]
    [InlineData("{if:model:a = 1}x{/if}", "'=' is not an operator")]
    [InlineData("{if:group:a && auth}x{/if}", "'&&' is not an operator")]
    [InlineData("{if:group:a or model:b = 1}x{/if}", "'=' is not an operator")]
    [InlineData("{if:model:a>1}x{/if}", "is not an operator")]
    [InlineData("{if:model:a eq two words}x{/if}", "quote a value with spaces")]
    [InlineData("{if:auth}{elseif:model:a|length}x{/if}", "Filters only work")]
    [InlineData("{foreach:model:a|reverse}x{/foreach}", "Filters only work")]
    [InlineData("{switch:model:a|lower}{/switch}", "Filters only work")]
    [InlineData("{partial:p a=model:b|upper}", "Filters only work")]
    [InlineData("{partial:p a=\"{t:home.title}\"}", "is plain text")]
    [InlineData("{foreach:model:a as r}{partial:p a='Hi {item:name}'}{/foreach}", "write a=item:name")]
    public void MistakeIsAnError(string source, string expected) => Assert.Contains(expected, Error(source));

    [Theory]
    [InlineData("<script>const x = { empty }; const y = { default }; f({end}); const o = {else:1, elif};</script>")]
    [InlineData("<script>a = {if:1,\n b:2}; export { default } from './x'; s.replace(/{/g, '')</script>")]
    [InlineData("<style>.a{color:red}\n.b { layout: grid }</style>")]
    [InlineData("<!-- {else if x} {layout:layouts/main} {partial: -->")]
    [InlineData("<div :class=\"{ empty }\">{{ default }} {{ else }}</div>")]
    [InlineData("<p>{end} { empty } {if you like} {elsewhere} {/g}</p>")]
    [InlineData("{if:model:a eq 'x == y|z'}a{/if}{if:model:url eq /p?q=1}b{/if}")]
    [InlineData("{partial:p a=\"{braces}\" b=\"{color:red}\"}")]
    [InlineData("<div x-data=\"{form:{name:''},\n open:false}\">x</div>")]
    [InlineData("<div x-data=\"{switch:false,\n a:1}\">x</div>")]
    [InlineData("<div data-options='{widget:true,\n a:1}'>x</div>")]
    [InlineData("{if:group:Sales lt}a{/if}{if:group:R&&D}a{/if}{if:permission:a=b}a{/if}{if:auth or accessgroup:x>y}a{/if}")]
    [InlineData("{if:item:op eq >=}a{/if}{if:item:op eq =}a{/if}{if:item:op ne ||}a{/if}{if:item:op eq lt}a{/if}{if:auth and item:op eq !}a{/if}")]
    public void LookalikeStaysAllowed(string source) => TemplateParser.Parse(source);
}
