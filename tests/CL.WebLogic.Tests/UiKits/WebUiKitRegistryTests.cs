using CL.WebLogic.Configuration.Models;
using CL.WebLogic.Configuration.Services;
using CL.WebLogic.Forms.Models;
using CL.WebLogic.Forms.Rendering;
using CL.WebLogic.Forms.Services;
using CL.WebLogic.Tests.Forms;
using CL.WebLogic.Routing.Models;
using CL.WebLogic.UiKits.Models;
using CL.WebLogic.UiKits.Services;

namespace CL.WebLogic.Tests.UiKits;

public sealed class WebUiKitRegistryTests
{
    private static readonly object Plugin = new();

    private static WebUiKitDocument Document(string name, string body = "") =>
        WebUiKitReader.Read($$"""{ "schemaVersion": 1, "name": "{{name}}"{{(body.Length > 0 ? "," + body : "")}} }""", name + ".json");

    [Fact]
    public void Only_plain_is_built_in()
    {
        var registry = new WebUiKitRegistry([], [], FormTestServices.Config());
        Assert.Equal("plain", Assert.Single(registry.Kits).Name);
        Assert.Equal("plain", registry.Current.Name);
        Assert.Null(registry.Problem);
    }

    [Fact]
    public void Nobody_takes_over_a_name()
    {
        var app = WebUiKitSource.Json("""{ "schemaVersion": 1, "name": "app" }""");
        var registry = new WebUiKitRegistry([app], [], FormTestServices.Config());
        var mine = registry.Find("app");

        Assert.Throws<InvalidOperationException>(() => registry.Add(Document("app"), Plugin));
        Assert.Throws<InvalidOperationException>(() => registry.Add(Document("plain"), Plugin));
        registry.Remove(Plugin); // what a failed contribution rolls back with
        Assert.Same(mine, registry.Find("app"));

        var twice = Assert.Throws<WebUiKitException>(() => new WebUiKitRegistry([app, app], [], FormTestServices.Config()));
        Assert.Contains("already used", twice.Message);
        Assert.Contains("already used", Assert.Throws<WebUiKitException>(() =>
            new WebUiKitRegistry([WebUiKitSource.Json("""{ "schemaVersion": 1, "name": "plain" }""")], [], FormTestServices.Config())).Message);
    }

    [Fact]
    public void Plugin_kits_go_with_their_owner_and_the_site_falls_back_to_plain()
    {
        var holder = new WebLogicConfigHolder(new WebLogicConfig { UiKit = "theirs" });
        var registry = new WebUiKitRegistry([], [], holder);
        Assert.Contains("'theirs' is not registered", registry.Problem);

        registry.Add(Document("theirs", "\"extends\": \"plain\""), Plugin);
        registry.AddHandler(new Bracket("theirs"), Plugin);
        Assert.Null(registry.Problem);
        Assert.Equal("theirs", registry.Current.Name);
        Assert.Single(registry.HandlersOf(registry.Current));
        var old = registry.Current;

        registry.Remove(Plugin);
        Assert.Equal("plain", registry.Current.Name);
        Assert.Empty(registry.HandlersOf(old));
        Assert.NotNull(registry.Problem);
        Assert.Throws<InvalidOperationException>(() => registry.Get("theirs"));
    }

    [Fact]
    public void A_kit_waits_for_the_kit_it_extends_and_takes_nobody_elses()
    {
        static WebContributorDescriptor Contributor(string id) => new() { Id = id, Name = id };
        const string look = "\"form\": { \"parts\": { \"form\": \"LOOK\" } }";
        var registry = new WebUiKitRegistry([], [], FormTestServices.Config(c => c.UiKit = "brand"));
        var (a, b) = (Contributor("a"), Contributor("b"));
        registry.Add(Document("base", look.Replace("LOOK", "one")), a);
        registry.AddHandler(new Bracket("base"), a);
        registry.Add(Document("brand", "\"extends\": \"base\""), b);
        Assert.Equal("one", registry.Current.Part(WebUiKitPart.Form)!.Class);
        Assert.Single(registry.HandlersOf(registry.Current));

        registry.Remove(a); // unloaded: brand would link files that are gone
        Assert.Equal("plain", registry.Current.Name);
        Assert.NotNull(registry.Problem);

        var stranger = Contributor("c");
        registry.Add(Document("base", look.Replace("LOOK", "strange")), stranger);
        registry.AddHandler(new Bracket("base"), stranger);
        Assert.Null(registry.Find("brand"));
        registry.Remove(stranger);

        registry.Add(Document("base", look.Replace("LOOK", "two")), Contributor("a")); // loaded again, a new version
        Assert.Equal("two", registry.Current.Part(WebUiKitPart.Form)!.Class);
        Assert.Null(registry.Problem);
    }

    [Fact]
    public async Task Errors_can_come_before_the_control_and_check_texts_in_an_element()
    {
        var kits = new WebUiKitRegistry([WebUiKitSource.Json("""
            { "schemaVersion": 1, "name": "k", "form": { "errorPosition": "before-control", "checkLabelPosition": "around",
              "parts": { "error": "err", "check": null, "checkText": "txt", "required": null, "checkMark": { "tag": "i", "class": "m" }, "inputGroupText": "affix", "suffix": "end" } } }
            """)], [], FormTestServices.Config(c => c.UiKit = "k"));
        var definition = WebFormDefinitionBuilder.Build(typeof(AllTypesForm));
        (definition.Field("Tel")!.Prefix, definition.Field("Tel")!.Suffix) = ("+45", "!");
        var errors = new WebFormErrors();
        foreach (var name in new[] { "Email", "Checkbox", "Radio" })
            errors.Add(name, "No");
        var html = await new WebFormRenderer(FormTestServices.RendererServices(kits: kits))
            .RenderAsync(new WebFormRenderRequest { Definition = definition, Errors = errors }, CancellationToken.None);

        Assert.Matches("<span class=\"affix\">&#x2B;45</span><input [^>]*><span class=\"end\">!</span>", html);
        Assert.Matches("</label><div class=\"err\"[^>]*>No</div><input type=\"email\"[^>]* data-wl-control=\"before\">", html);
        Assert.Matches("data-wl-field=\"Checkbox\"><div class=\"err\"[^>]*>No</div><label [^>]*data-wl-control=\"before\"[^>]*><input [^>]*><i class=\"m\" aria-hidden=\"true\"></i> <span class=\"txt\">I accept the terms</span></label>", html);
        Assert.Matches("<legend>Radio</legend><div class=\"err\"[^>]*>No</div><div data-wl-control=\"before\"><label", html);
        Assert.Contains("<span class=\"txt\">Small</span>", html);
    }

    [Fact]
    public async Task Classes_with_markup_characters_are_encoded()
    {
        var kits = new WebUiKitRegistry([WebUiKitSource.Json("""{ "schemaVersion": 1, "name": "tw", "form": { "parts": { "form": "[&>*]:mt-1 after:content-['*'] x\" onclick=\"y" } } }""")],
            [], FormTestServices.Config(c => c.UiKit = "tw"));
        var html = await new WebFormRenderer(FormTestServices.RendererServices(kits: kits))
            .RenderAsync(new WebFormRenderRequest { Definition = WebFormDefinitionBuilder.Build(typeof(ThreeStepForm)) }, CancellationToken.None);
        Assert.Contains("class=\"[&amp;&gt;*]:mt-1 after:content-[&#x27;*&#x27;] x&quot; onclick=&quot;y\"", html);
    }

    [Fact]
    public async Task The_librarys_role_wins_over_the_kits()
    {
        var kits = new WebUiKitRegistry([WebUiKitSource.Json("""
            { "schemaVersion": 1, "name": "roles", "form": { "parts": {
                "summary": { "attributes": { "role": "note" } }, "input": { "attributes": { "role": "none" } }, "checkInput": { "attributes": { "role": "none" } } } } }
            """)], [], FormTestServices.Config(c => c.UiKit = "roles"));
        var errors = new WebFormErrors();
        errors.Add("", "No");
        var definition = WebFormDefinitionBuilder.Build(typeof(AllTypesForm));
        definition.Field("Checkbox")!.Type = WebFieldType.Switch;
        var html = await new WebFormRenderer(FormTestServices.RendererServices(kits: kits)).RenderAsync(new WebFormRenderRequest { Definition = definition, Errors = errors }, CancellationToken.None);

        Assert.Contains("<div role=\"alert\" data-wl-error=\"\">", html);
        Assert.Contains("role=\"combobox\"", html);
        Assert.Contains("role=\"switch\"", html);
        Assert.DoesNotMatch("<[^>]* role=\"[^\"]*\"[^>]* role=", html);
    }

    [Fact]
    public void Plugin_handlers_are_for_their_own_kits()
    {
        var registry = new WebUiKitRegistry([WebUiKitSource.Json("""{ "schemaVersion": 1, "name": "app" }""")], [], FormTestServices.Config());
        registry.Add(Document("theirs"), new object());
        Assert.Contains("another contributor", Assert.Throws<InvalidOperationException>(() => registry.AddHandler(new Bracket("app"), Plugin)).Message);
        Assert.Throws<InvalidOperationException>(() => registry.AddHandler(new Bracket("plain"), Plugin));
        Assert.Throws<InvalidOperationException>(() => registry.AddHandler(new Bracket("theirs"), Plugin));
        Assert.Contains("not registered", Assert.Throws<InvalidOperationException>(() => new WebUiKitRegistry([], [new Bracket("nope")], FormTestServices.Config())).Message);
        Assert.Contains("already has the handler", Assert.Throws<InvalidOperationException>(() =>
            new WebUiKitRegistry([], [new Bracket("plain"), new Bracket("plain")], FormTestServices.Config())).Message);
    }

    [Fact]
    public async Task A_handler_replaces_what_it_answers_for_and_the_extended_kits_handler_gets_the_rest()
    {
        var kits = new WebUiKitRegistry(
            [WebUiKitSource.Json("""{ "schemaVersion": 1, "name": "child", "extends": "plain" }""")],
            [new Bracket("child", WebFormPart.Label), new Bracket("plain", WebFormPart.Label, WebFormPart.Help)],
            FormTestServices.Config(c => c.UiKit = "child"));
        var services = FormTestServices.RendererServices(kits: kits);
        var html = await new WebFormRenderer(services).RenderAsync(new WebFormRenderRequest { Definition = WebFormDefinitionBuilder.Build(typeof(AllTypesForm)) }, CancellationToken.None);

        Assert.Contains("[child Label Text <label class=\"wl-label\" for=\"wl-form-all-types-Text\">", html);
        Assert.Contains("[plain Help Text <div class=\"wl-help\"", html);
        Assert.DoesNotContain("[plain Label", html);
        Assert.Contains("<input type=\"text\" class=\"wl-input\" id=\"wl-form-all-types-Text\"", html); // the rest is standard
        Assert.Contains("[child Label Repeater[__index__].Name ", html); // the template of new items too
    }

    [Fact]
    public async Task Every_part_is_offered()
    {
        var seen = new Bracket("plain");
        var services = FormTestServices.RendererServices(kits: new WebUiKitRegistry([], [seen], FormTestServices.Config()));
        var errors = new WebFormErrors();
        errors.Add("Text", "Wrong");
        var renderer = new WebFormRenderer(services);
        await renderer.RenderAsync(new WebFormRenderRequest { Definition = WebFormDefinitionBuilder.Build(typeof(AllTypesForm)), Errors = errors }, CancellationToken.None);
        await renderer.RenderAsync(new WebFormRenderRequest { Definition = WebFormDefinitionBuilder.Build(typeof(ThreeStepForm)) }, CancellationToken.None);
        Assert.Equal(Enum.GetValues<WebFormPart>(), seen.Seen.Distinct().Order());
    }

    private sealed class Bracket(string kit, params WebFormPart[] parts) : IWebUiKitHandler
    {
        public List<WebFormPart> Seen { get; } = [];

        public string Kit => kit;

        public ValueTask<string?> RenderAsync(WebFormPart part, WebFormPartContext context, CancellationToken cancellationToken)
        {
            Seen.Add(part);
            return new(parts.Contains(part) ? $"[{kit} {part} {context.Key} {context.Standard}]" : null);
        }
    }
}
