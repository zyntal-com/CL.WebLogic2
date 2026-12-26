using System.ComponentModel.DataAnnotations;
using System.Text.Json.Nodes;
using CL.WebLogic.Configuration.Models;
using CL.WebLogic.Forms.Attributes;
using CL.WebLogic.Forms.Models;
using CL.WebLogic.Forms.Services;
using CL.WebLogic.Hosting.Services;
using CL.WebLogic.Results;
using CL.WebLogic.Routing.Models;
using CL.WebLogic.Routing.Services;
using CL.WebLogic.Testing.Services;
using CL.WebLogic.Tests.Forms;
using CL.WebLogic.Theming.Services;
using CL.WebLogic.UiKits.Services;
using Microsoft.Extensions.DependencyInjection;

namespace CL.WebLogic.IntegrationTests.UiKits;

/// <summary>A site with the sample kits, a page with every field type, a wizard and controls that save at once.</summary>
internal static class UiKitTestSite
{
    public static async Task<WebLogicTestHost> StartAsync(string kit = "plain", Action<WebLogicConfig>? configure = null, Action<WebLogicBuilder>? builder = null)
    {
        var config = new WebLogicConfig { UiKit = kit };
        config.Forms.MinSubmitSeconds = 0;
        configure?.Invoke(config);
        var host = await WebLogicTestHost.StartAsync(new WebLogicTestHostOptions
        {
            EnvironmentName = "Development",
            Config = config,
            ConfigureWebLogic = web =>
            {
                foreach (var name in Chain(kit).Union(["bootstrap5", "bootstrap6"]))
                    web.AddUiKit(KitFile(name));
                web.AddForm<AllTypesForm>().AddForm<ThreeStepForm>().AddForm<NewFieldsForm>()
                   .ConfigureForm<AllTypesForm, Extras>()
                   .AddFormOptions("cities", [new WebFieldOption("Aarhus", "Aarhus"), new WebFieldOption("Bergen", "Bergen")])
                   .AddContributor(new DelegateContributor(Routes), new WebContributorDescriptor { Id = "tests.kits", Name = "Kits" });
                builder?.Invoke(web);
            }
        });
        host.WriteContentFile("theme/layouts/main.html", """
            <!doctype html><html lang="en"><head><meta charset="utf-8"><link rel="icon" href="data:,"><title>{model:title}</title>{ui_kit}<link rel="stylesheet" href="{asset:site.css}">{weblogic_scripts}</head>
            <body><main>{renderbody}</main></body></html>
            """);
        host.WriteContentFile("theme/assets/site.css", "main { max-width: 44rem; margin: 2rem auto; padding: 0 1rem; } body { font-family: system-ui, sans-serif; }");
        host.WriteContentFile("theme/templates/form.html", "{layout:layouts/main}<h1>Form</h1>{form:all-types}<h2>New fields</h2>{form:new-fields}");
        host.WriteContentFile("theme/templates/wizard.html", "{layout:layouts/main}<h1>Wizard</h1>{form:three-steps kit=\"bootstrap5\" class=\"tall\" submit=\"Go\"}");
        host.WriteContentFile("theme/templates/steps.html", "{layout:layouts/main}<h1>Steps</h1>{form:three-steps}");
        host.WriteContentFile("theme/templates/save.html", """
            {layout:layouts/main}<h1>Save</h1>
            <div data-wl-field="lamp"><label><input type="checkbox" role="switch" id="lamp" name="lamp" data-wl-save="/save"> Lamp</label> <span data-wl-save-status></span></div>
            <div data-wl-field="bad"><label><input type="checkbox" role="switch" id="bad" name="bad" data-wl-save="/save"> Broken</label></div>
            <div data-wl-field="level"><label for="level">Level</label><input type="range" id="level" name="level" min="0" max="10" value="2" data-wl-save="/save"></div>
            <button type="button" id="remove" data-wl-action="/remove" data-wl-confirm="Remove it?" data-wl-confirm-variant="danger">Remove</button>
            """);
        CopyStylesheet(host, "samples/StarterWebsite/theme/assets/vendor/bootstrap/bootstrap.min.css", "vendor/bootstrap/bootstrap.min.css");
        CopyStylesheet(host, "samples/ui-kits/vendor/bootstrap/6.0.0-alpha.2/bootstrap.min.css", "vendor/bootstrap/6.0.0-alpha.2/bootstrap.min.css");
        foreach (var asset in Chain(kit).SelectMany(name => KitJson(name)["assets"]?["styles"]?.AsArray() ?? []).Select(a => a!.GetValue<string>()).Where(a => !a.StartsWith("vendor/bootstrap/", StringComparison.Ordinal)))
        {
            CopyStylesheet(host, "samples/ui-kits/" + asset, asset);
        }
        // The kit guard looked for the stylesheets at startup, before they were written here.
        host.Services.GetRequiredService<ThemeAssetResolver>().Invalidate();
        return host;
    }

    public static string KitFile(string name) => RepoFiles.Path($"samples/ui-kits/{name}.uikit.json");

    /// <summary>The names of all sample kits.</summary>
    public static IReadOnlyList<string> SampleKits { get; } =
        [.. Directory.EnumerateFiles(RepoFiles.Path("samples/ui-kits"), "*.uikit.json").Select(f => Path.GetFileName(f)[..^".uikit.json".Length]).Order(StringComparer.Ordinal)];

    private static JsonNode KitJson(string name) => JsonNode.Parse(File.ReadAllText(KitFile(name)))!;

    /// <summary>A sample kit and the sample kits it extends.</summary>
    private static IEnumerable<string> Chain(string kit)
    {
        for (var name = kit; name is not null && SampleKits.Contains(name); name = KitJson(name)["extends"]?.GetValue<string>())
            yield return name;
    }

    private static void CopyStylesheet(WebLogicTestHost host, string source, string asset) =>
        host.WriteContentFile("theme/assets/" + asset, File.ReadAllText(RepoFiles.Path(source)));

    private static void Routes(WebContributionBuilder b)
    {
        foreach (var page in new[] { "form", "wizard", "steps", "save" })
            b.MapPage("/" + page, (_, _) => ValueTask.FromResult<WebResult>(WebResult.Page("templates/" + page, new { title = page }))).AllowAnonymous();
        b.MapPage("/form", async (r, ct) => (await r.Forms.BindAsync<AllTypesForm>(ct)) is { IsValid: false } invalid ? invalid.Invalid("Please check the form.") : FormResult.Success("Saved."), "POST").AllowAnonymous();
        foreach (var page in new[] { "wizard", "steps" })
        {
            b.MapPage("/" + page, async (r, ct) =>
            {
                var submission = await r.Forms.BindAsync<ThreeStepForm>(ct);
                return submission is { IsComplete: true, IsValid: true } ? FormResult.Success("Done.") : submission.Continue("templates/" + page);
            }, "POST").AllowAnonymous();
        }
        b.MapApi("/save", async (r, ct) =>
        {
            using var reader = new StreamReader(r.HttpContext.Request.Body);
            var body = await reader.ReadToEndAsync(ct);
            return body.Contains("\"bad\"", StringComparison.Ordinal) ? (WebResult)WebResult.Json(new { ok = false, message = "The lamp is broken." }) : WebResult.NoContent();
        }, "POST").AllowAnonymous();
        b.MapApi("/remove", (_, _) => ValueTask.FromResult<WebResult>(WebResult.Json(new { message = "Removed." })), "POST").AllowAnonymous();
    }

    /// <summary>Field features that came with the kits.</summary>
    [WebForm(Id = "new-fields")]
    public sealed class NewFieldsForm
    {
        [WebField(WebFieldType.Switch, Help = "Can be changed later"), Required]
        public bool Alerts { get; set; } = true;

        [WebField(Prefix = "https://", Suffix = ".example"), Required]
        public string? Site { get; set; }

        [WebField(WebFieldType.Select, Suffix = "!"), WebOptions("a|A")]
        public string? Letter { get; set; }
    }

    /// <summary>The same from code.</summary>
    private sealed class Extras : IWebFormConfigurator<AllTypesForm>
    {
        public void Configure(WebFormBuilder<AllTypesForm> form)
        {
            form.Field(f => f.Number).Affix("€", "each");
        }
    }
}
