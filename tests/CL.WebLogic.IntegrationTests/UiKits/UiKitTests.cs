using System.Text.Json;
using System.Text.RegularExpressions;
using CL.WebLogic.Configuration.Models;
using CL.WebLogic.Configuration.Services;
using CL.WebLogic.Hosting.Services;
using CL.WebLogic.IntegrationTests.Forms;
using CL.WebLogic.Results;
using CL.WebLogic.Routing.Models;
using CL.WebLogic.Routing.Services;
using CL.WebLogic.Testing.Services;
using CL.WebLogic.UiKits.Models;
using CL.WebLogic.UiKits.Services;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Diagnostics.HealthChecks;

namespace CL.WebLogic.IntegrationTests.UiKits;

public sealed partial class UiKitTests
{
    private const string PluginKit = """
        { "schemaVersion": 1, "name": "theirs", "extends": "plain",
          "form": { "parts": { "form": "their-form" } },
          "assets": { "styles": ["theirs:kit.css"], "scripts": [{ "path": "kit.js", "type": "module" }, { "path": "old.js", "type": "classic" }] } }
        """;

    [Fact]
    public async Task The_configured_kit_reaches_forms_the_browser_and_the_layout()
    {
        await using var host = await UiKitTestSite.StartAsync("bootstrap6");
        using var page = await host.Client.GetAsync("/form");
        var html = await page.Content.ReadAsStringAsync();

        Assert.Contains(page.Headers.GetValues("Link"), l => l.StartsWith("</assets/vendor/bootstrap/", StringComparison.Ordinal) && l.EndsWith("; rel=preload; as=style", StringComparison.Ordinal));
        Assert.Contains("<button type=\"submit\" class=\"btn-solid theme-primary\">", html);
        Assert.Matches("<link rel=\"stylesheet\" href=\"/assets/vendor/bootstrap/6\\.0\\.0-alpha\\.2/bootstrap\\.min\\.css\\?v=[0-9a-f]+\">", html);
        Assert.True(html.IndexOf("bootstrap.min.css", StringComparison.Ordinal) < html.IndexOf("site.css", StringComparison.Ordinal)); // {ui_kit} decides the order
        var config = JsonElement.Parse(WlConfig().Match(html).Groups[1].Value);
        Assert.Equal("bootstrap6", config.GetProperty("uiKit").GetProperty("name").GetString());
        Assert.Equal("is-invalid", config.GetProperty("uiKit").GetProperty("invalid").GetString());
        Assert.DoesNotContain("\"kit\":", Schema().Match(html).Groups[1].Value); // the page's kit is not repeated per form
    }

    [Fact]
    public async Task Without_a_setting_the_kit_is_plain_and_the_page_carries_no_kit()
    {
        await using var host = await UiKitTestSite.StartAsync();
        var html = await host.Client.GetStringAsync("/form");
        Assert.Contains("class=\"wl-form\"", html);
        Assert.Contains("\"uiKit\":null", html);
        Assert.DoesNotContain("bootstrap", html);
    }

    [Fact]
    public async Task Bootstrap6_switches_sliders_and_groups()
    {
        await using var host = await UiKitTestSite.StartAsync("bootstrap6");
        var html = await host.Client.GetStringAsync("/form");
        Assert.Contains("<div class=\"form-field mb-5\" data-wl-field=\"Alerts\"><div class=\"switch\"><input type=\"checkbox\" switch value=\"true\" id=\"wl-form-new-fields-Alerts\" name=\"Alerts\" required aria-describedby=\"wl-form-new-fields-Alerts-help\" role=\"switch\"></div>"
            + "<div class=\"form-field-content\" data-wl-error-slot><label for=\"wl-form-new-fields-Alerts\">Alerts <span class=\"fg-danger\" aria-hidden=\"true\">*</span></label><div class=\"form-text\" id=\"wl-form-new-fields-Alerts-help\">Can be changed later</div></div></div>", html);
        Assert.Contains("<div class=\"form-range\" data-wl-value-variable=\"--bs-range-fill\"><input type=\"range\" class=\"form-range-input\"", html);
        Assert.Contains("<div class=\"input-group\" data-wl-input-group><span class=\"input-group-text\">https://</span><input type=\"text\" class=\"form-control\"", html);
        Assert.Contains("<span class=\"input-group-text\">.example</span></div>", html);
    }

    [Fact]
    public async Task A_form_with_its_own_kit_carries_it_and_keeps_its_options_in_every_wizard_step()
    {
        await using var host = await UiKitTestSite.StartAsync("bootstrap6");
        var html = await host.Client.GetStringAsync("/wizard");
        Assert.Contains("class=\"wl-form tall\"", html);
        Assert.Contains("class=\"btn btn-primary\">Go</button>", html);
        Assert.Contains("\"kit\":{\"name\":\"bootstrap5\"", Schema().Match(html).Groups[1].Value);

        // 5.1 rendered every later step with the site's renderer and without class and submit text.
        for (var step = 0; step < 2; step++)
        {
            var response = await host.Client.SendAsync(FormsTestSite.AsClient(new HttpRequestMessage(HttpMethod.Post, "/wizard")
            {
                Content = FormsTestSite.Post(html, (step == 0 ? "First" : "Second", "x"))
            }));
            var body = JsonElement.Parse(await response.Content.ReadAsStringAsync());
            html = body.GetProperty("commands")[0].GetProperty("html").GetString()!;
            Assert.Contains("class=\"wl-form tall\"", html);
            Assert.Contains("class=\"btn btn-primary\">Go</button>", html);
            Assert.Contains("class=\"btn btn-outline-secondary\" name=\"__wl_wizard_back\"", html);
            Assert.Contains("\"kit\":{\"name\":\"bootstrap5\"", html);
        }
    }

    [Fact]
    public async Task Forged_wizard_options_are_ignored()
    {
        await using var host = await UiKitTestSite.StartAsync();
        var html = await host.Client.GetStringAsync("/steps");
        var response = await host.Client.SendAsync(FormsTestSite.AsClient(new HttpRequestMessage(HttpMethod.Post, "/steps")
        {
            Content = FormsTestSite.Post(html, ("First", "x"), ("__wl_wizard_options", "{\"Options\":{\"CssClass\":\"forged\"}}"))
        }));
        var body = await response.Content.ReadAsStringAsync();
        Assert.Contains("__wl_wizard", body);
        Assert.DoesNotContain("forged", body);
    }

    [Theory]
    [InlineData("nope", "UiKit 'nope' is not registered. Registered kits: bootstrap5, bootstrap6, plain.")]
    public async Task An_unknown_kit_stops_startup(string kit, string message)
    {
        var error = await Assert.ThrowsAnyAsync<Exception>(async () =>
        {
            await using (await UiKitTestSite.StartAsync(kit)) { }
        });
        Assert.Contains(message, error.ToString());
    }

    [Fact]
    public async Task An_invalid_application_kit_stops_startup_even_when_it_is_not_selected()
    {
        var error = await Assert.ThrowsAnyAsync<Exception>(async () =>
        {
            await using (await UiKitTestSite.StartAsync(builder: web => web.AddUiKit(WebUiKitSource.Json("""{ "schemaVersion": 1, "name": "x", "form": { "parts": { "label": "<b>" } } }""", "brand.uikit.json")))) { }
        });
        Assert.Contains("brand.uikit.json", error.ToString());
        Assert.Contains("form.parts.label.class", error.ToString());
    }

    [Fact]
    public void Removed_settings_say_what_replaces_them()
    {
        var config = new WebLogicConfig();
#pragma warning disable CS0618 // the removed settings
        config.Forms.Renderer = "mine";
        config.Client.UiAdapter = "mine";
#pragma warning restore CS0618
        var errors = config.Validate().Errors;
        Assert.Equal(2, errors.Count(e => e.Contains("was removed in 5.2") && e.Contains("\"uiKit\"")));
        Assert.Contains(new WebLogicConfig { UiKit = "Not A Name" }.Validate().Errors, e => e.StartsWith("UiKit must be", StringComparison.Ordinal));
        Assert.DoesNotContain("renderer", JsonSerializer.Serialize(new FormsConfig(), JsonSerializerOptions.Web), StringComparison.OrdinalIgnoreCase); // new files do not get the old key
    }

    [Fact]
    public async Task A_plugins_kit_comes_and_goes_with_it()
    {
        await using var host = await UiKitTestSite.StartAsync();
        host.WriteContentFile("theme/assets/kit.js", "");
        var registrar = host.Services.GetRequiredService<ContributorRegistrar>();
        var health = host.Services.GetRequiredService<HealthCheckService>();
        var holder = host.Services.GetRequiredService<WebLogicConfigHolder>();
        var plugin = new DelegateContributor(b =>
        {
            b.MapUiKit(WebUiKitSource.Json(PluginKit));
            b.MapUiKitHandler(new Badge());
        });
        await using (await registrar.RegisterAsync(plugin, new WebContributorDescriptor { Id = "plugin.kit", Name = "Kit", Kind = "Plugin" }, CancellationToken.None))
        {
            holder.Swap(new WebLogicConfig { UiKit = "theirs" });
            var html = await host.Client.GetStringAsync("/form");
            Assert.Contains("class=\"their-form\"", html);
            Assert.Contains("<badge>All types", html);
            Assert.Contains("href=\"/_weblogic/plugins/theirs/kit.css\"", html);
            Assert.Matches("<script type=\"module\" src=\"/assets/kit\\.js[^\"]*\" nonce=\"[^\"]+\"></script>", html);
            Assert.Matches("<script defer src=\"/assets/old\\.js\" nonce=\"[^\"]+\"></script>", html);
            Assert.Equal(HealthStatus.Healthy, (await health.CheckHealthAsync(r => r.Name == "weblogic")).Status);
        }

        var after = await host.Client.GetStringAsync("/form");
        Assert.Contains("class=\"wl-form\"", after);
        Assert.DoesNotContain("<badge>", after);
        Assert.Contains("\"uiKit\":null", after);
        Assert.Equal(HealthStatus.Degraded, (await health.CheckHealthAsync(r => r.Name == "weblogic")).Status);
        Assert.Single(host.Context.Log.Entries, e => e.Message.Contains("UI kit 'theirs' is not registered"));
    }

    [Fact]
    public async Task A_plugin_cannot_replace_an_application_kit_and_its_failed_attempt_removes_nothing()
    {
        await using var host = await UiKitTestSite.StartAsync("bootstrap5");
        var registrar = host.Services.GetRequiredService<ContributorRegistrar>();
        foreach (var name in new[] { "bootstrap5", "plain" })
        {
            var hijack = new DelegateContributor(b =>
            {
                b.MapUiKit(WebUiKitSource.Json("""{ "schemaVersion": 1, "name": "extra" }"""));
                b.MapUiKit(WebUiKitSource.Json($$"""{ "schemaVersion": 1, "name": "{{name}}" }"""));
            });
            await Assert.ThrowsAsync<InvalidOperationException>(() => registrar.RegisterAsync(hijack, new WebContributorDescriptor { Id = "plugin.bad", Name = "Bad" }, CancellationToken.None));
        }
        var kits = host.Services.GetRequiredService<WebUiKitRegistry>();
        Assert.Equal(["bootstrap5", "bootstrap6", "plain"], kits.Kits.Select(k => k.Name).Order());
        Assert.Contains("btn btn-primary", await host.Client.GetStringAsync("/form"));
    }

    [Fact]
    public async Task Theme_field_templates_win_over_the_kit()
    {
        await using var host = await UiKitTestSite.StartAsync("bootstrap5");
        host.WriteContentFile("theme/forms/fields/email.html", "<b>{model:label} in {model:kit}</b>{model:control|raw}");
        var html = await host.Client.GetStringAsync("/form");
        Assert.Contains("data-wl-field=\"Email\"><b>Email in bootstrap5</b><input type=\"email\" class=\"form-control\"", html);
        Assert.Contains("<label class=\"form-label\" for=\"wl-form-all-types-Text\">", html);
    }

    [Fact]
    public async Task A_themed_checkbox_gets_only_the_input_and_label_as_its_control()
    {
        await using var host = await UiKitTestSite.StartAsync("bootstrap6");
        host.WriteContentFile("theme/forms/fields/checkbox.html", "{model:control|raw}<i id=\"{model:id}-help\">{model:help}</i>");
        var html = await host.Client.GetStringAsync("/form");
        Assert.Single(Regex.Matches(html, "id=\"wl-form-all-types-Checkbox-help\""));
    }

    [Fact]
    public async Task A_wizard_goes_on_when_its_kit_is_gone()
    {
        await using var host = await UiKitTestSite.StartAsync();
        host.WriteContentFile("theme/templates/wizard.html", "{layout:layouts/main}{form:three-steps kit=\"theirs\" class=\"tall\"}");
        var registrar = host.Services.GetRequiredService<ContributorRegistrar>();
        string html;
        await using (await registrar.RegisterAsync(new DelegateContributor(b => b.MapUiKit(WebUiKitSource.Json(PluginKit))), new WebContributorDescriptor { Id = "plugin.kit", Name = "Kit" }, CancellationToken.None))
            html = await host.Client.GetStringAsync("/wizard");
        Assert.Contains("their-form tall", html);

        var response = await host.Client.SendAsync(FormsTestSite.AsClient(new HttpRequestMessage(HttpMethod.Post, "/wizard") { Content = FormsTestSite.Post(html, ("First", "x")) }));
        Assert.Contains("wl-form tall", await response.Content.ReadAsStringAsync());
        Assert.Contains("wl-form tall", await host.Client.GetStringAsync("/wizard"));
        Assert.Single(host.Context.Log.Entries, e => e.Message.Contains("UI kit 'theirs' is not registered"));
    }

    [Fact]
    public async Task The_kit_css_does_not_depend_on_the_client()
    {
        await using var host = await UiKitTestSite.StartAsync("bootstrap5", c => c.Client.Enabled = false);
        var html = await host.Client.GetStringAsync("/form");
        Assert.Contains("bootstrap.min.css", html);
        Assert.DoesNotContain("wl-config", html);
    }

    private sealed class Badge : IWebUiKitHandler
    {
        public string Kit => "theirs";

        public ValueTask<string?> RenderAsync(WebFormPart part, WebFormPartContext context, CancellationToken cancellationToken) =>
            new(part == WebFormPart.Form ? "<badge>" + context.Request.Definition.Title + "</badge>" + context.Standard : null);
    }

    [GeneratedRegex("<script type=\"application/json\" id=\"wl-config\">(.*?)</script>")]
    private static partial Regex WlConfig();

    [GeneratedRegex("<script type=\"application/json\" data-wl-form-schema>(.*?)</script>")]
    private static partial Regex Schema();
}
