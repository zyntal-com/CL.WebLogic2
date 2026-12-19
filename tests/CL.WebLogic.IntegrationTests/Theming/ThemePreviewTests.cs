using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using CL.WebLogic.IntegrationTests.Security;
using CL.WebLogic.Results;
using CL.WebLogic.Routing.Services;
using CL.WebLogic.Testing.Services;

namespace CL.WebLogic.IntegrationTests.Theming;

public sealed class ThemePreviewTests
{
    private static async Task<WebLogicTestHost> StartAsync()
    {
        var host = await SecurityTestSite.StartAsync(config =>
        {
            config.Theme.LocalPath = "themes/main";
            config.Theme.Settings["accent"] = "#00ff00";
        }, web => web.AddContributor(new DelegateContributor(b =>
            b.MapPage("/home", (_, _) => ValueTask.FromResult<WebResult>(WebResult.Page("templates/home"))).AllowAnonymous()),
            new CL.WebLogic.Routing.Models.WebContributorDescriptor { Id = "tests.theme", Name = "Theme" }));

        host.WriteContentFile("themes/main/theme.json", """{ "name": "Main", "settings": { "accent": { "type": "color", "default": "#000000" } } }""");
        host.WriteContentFile("themes/main/layouts/site.html", "<html><head>{theme_css}</head><body>{renderbody}</body></html>");
        host.WriteContentFile("themes/main/templates/home.html", "{layout:layouts/site}<h1>{block:title}main{/block}</h1>");
        host.WriteContentFile("themes/main/assets/site.css", "main");
        host.WriteContentFile("themes/dark/theme.json", """{ "name": "Dark", "parent": "main", "settings": { "accent": { "type": "color", "default": "#111111" } } }""");
        host.WriteContentFile("themes/dark/templates/home.html", "{extends:parent}{block:title}dark{/block}");
        host.WriteContentFile("themes/dark/assets/site.css", "dark");
        return host;
    }

    private static async Task<HttpResponseMessage> SendAsync(HttpClient client, HttpMethod method, object? body = null)
    {
        var token = await SecurityTestSite.GetCsrfTokenAsync(client);
        var request = new HttpRequestMessage(method, "/_weblogic/theme/preview") { Content = body is null ? null : JsonContent.Create(body) };
        request.Headers.Add("X-CSRF-Token", token);
        return await client.SendAsync(request);
    }

    [Fact]
    public async Task An_admin_previews_a_derived_theme_in_their_own_session_only()
    {
        await using var host = await StartAsync();
        var admin = host.CreateClient();
        await admin.GetAsync("/signin?user=admin&perms=weblogic.theme.preview");
        var visitor = host.CreateClient();

        var home = await visitor.GetStringAsync("/home");
        Assert.Contains("<h1>main</h1>", home);
        Assert.Contains(":root{--theme-accent:#00ff00;}", home);

        var list = await admin.GetFromJsonAsync<JsonElement>("/_weblogic/theme/preview");
        Assert.Equal(["dark", "main"], list.GetProperty("themes").EnumerateArray().Select(t => t.GetString()));

        Assert.Equal(HttpStatusCode.BadRequest, (await SendAsync(admin, HttpMethod.Post, new { theme = "../etc" })).StatusCode);
        Assert.Equal(HttpStatusCode.NoContent, (await SendAsync(admin, HttpMethod.Post, new { theme = "dark" })).StatusCode);

        Assert.Contains("<h1>dark</h1>", await admin.GetStringAsync("/home"));
        Assert.Equal("dark", await admin.GetStringAsync("/assets/site.css"));
        Assert.Contains("<h1>main</h1>", await visitor.GetStringAsync("/home"));
        Assert.Equal("main", await visitor.GetStringAsync("/assets/site.css"));

        Assert.Equal(HttpStatusCode.NoContent, (await SendAsync(admin, HttpMethod.Delete)).StatusCode);
        Assert.Contains("<h1>main</h1>", await admin.GetStringAsync("/home"));
    }

    [Fact]
    public async Task Users_without_the_permission_cannot_preview_and_sign_out_ends_it()
    {
        await using var host = await StartAsync();
        var user = host.CreateClient();
        await user.GetAsync("/signin?user=bob");
        Assert.Equal(HttpStatusCode.Forbidden, (await SendAsync(user, HttpMethod.Post, new { theme = "dark" })).StatusCode);

        var admin = host.CreateClient();
        await admin.GetAsync("/signin?user=admin&perms=weblogic.theme.preview");
        await SendAsync(admin, HttpMethod.Post, new { theme = "dark" });
        Assert.Contains("<h1>dark</h1>", await admin.GetStringAsync("/home"));
        await admin.GetAsync("/signout");
        Assert.Contains("<h1>main</h1>", await admin.GetStringAsync("/home"));
    }
}
