using System.Net;
using System.Net.Http.Json;
using System.Text;
using System.Text.Json;
using CL.WebLogic.IntegrationTests.Security;
using CL.WebLogic.IntegrationTests.Widgets;

namespace CL.WebLogic.IntegrationTests.Dashboard;

public sealed class DashboardSaveTests
{
    private static async Task<HttpResponseMessage> PutJsonAsync(HttpClient client, string token, string json)
    {
        var request = new HttpRequestMessage(HttpMethod.Put, "/_weblogic/dashboard/home") { Content = new StringContent(json, Encoding.UTF8, "application/json") };
        request.Headers.Add("X-CSRF-Token", token);
        return await client.SendAsync(request);
    }

    private static List<string> Names(JsonElement layout) =>
        layout.GetProperty("items").EnumerateArray().Select(i => i.GetProperty("widgetName").GetString()!).ToList();

    [Fact]
    public async Task A_save_keeps_the_items_the_caller_cannot_see() // audit L34
    {
        await using var host = await WidgetTestSite.StartAsync(web: w =>
            w.AddContributor(new CL.WebLogic.Testing.Services.DelegateContributor(b => CL.WebLogic.Widgets.Services.WebWidgetContributionExtensions.MapWidget(b, "payroll",
                    (_, _) => ValueTask.FromResult(CL.WebLogic.Widgets.Models.WebWidgetResult.FromHtml("<p>pay</p>")),
                    o => o.Access = new CL.WebLogic.Security.Authorization.WebAccessRule { Permissions = ["payroll.read"] })),
                new CL.WebLogic.Routing.Models.WebContributorDescriptor { Id = "tests.payroll", Name = "Payroll" }));

        // Signed in with the permission: greeting, payroll, greeting.
        await host.Client.GetAsync("/signin?user=u1&perms=payroll.read");
        var token = await SecurityTestSite.GetCsrfTokenAsync(host.Client);
        var full = await PutJsonAsync(host.Client, token, """
            {"version":0,"items":[{"instanceId":"","widgetName":"greeting","zone":"main","order":0,"parameters":{}},
              {"instanceId":"","widgetName":"payroll","zone":"main","order":1,"parameters":{"account":"ceo"}},
              {"instanceId":"","widgetName":"greeting","zone":"main","order":2,"parameters":{"name":"Bo"}}]}
            """);
        Assert.Equal(HttpStatusCode.OK, full.StatusCode);
        var payrollId = (await full.Content.ReadFromJsonAsync<JsonElement>()).GetProperty("items")[1].GetProperty("instanceId").GetString();

        // The same user without the permission sees (and saves) only the greetings, reversed.
        var limited = host.CreateClient();
        await limited.GetAsync("/signin?user=u1");
        var seen = await limited.GetFromJsonAsync<JsonElement>("/_weblogic/dashboard/home");
        Assert.Equal(["greeting", "greeting"], Names(seen));
        var reversed = seen.GetProperty("items").EnumerateArray().Reverse()
            .Select((item, order) => new { instanceId = item.GetProperty("instanceId").GetString(), widgetName = "greeting", zone = "main", order, parameters = new { } });
        var limitedToken = await SecurityTestSite.GetCsrfTokenAsync(limited);
        var saved = await PutJsonAsync(limited, limitedToken, JsonSerializer.Serialize(new { version = 1, items = reversed }));
        Assert.Equal(HttpStatusCode.OK, saved.StatusCode);
        Assert.Equal(["greeting", "greeting"], Names(await saved.Content.ReadFromJsonAsync<JsonElement>())); // the answer stays filtered

        // Taking over the hidden item's instance id is refused.
        var hijack = JsonSerializer.Serialize(new { version = 2, items = new[] { new { instanceId = payrollId, widgetName = "greeting", zone = "main" } } });
        Assert.Equal(HttpStatusCode.BadRequest, (await PutJsonAsync(limited, limitedToken, hijack)).StatusCode);

        var after = await host.Client.GetFromJsonAsync<JsonElement>("/_weblogic/dashboard/home");
        Assert.Equal(["greeting", "payroll", "greeting"], Names(after));
        Assert.Equal(payrollId, after.GetProperty("items")[1].GetProperty("instanceId").GetString());
        Assert.Equal("ceo", after.GetProperty("items")[1].GetProperty("parameters").GetProperty("account").GetString());
    }

    [Theory] // audit L36: nulls in the body threw NullReferenceException (500)
    [InlineData("""{"version":0,"items":[null]}""")]
    [InlineData("""{"version":0,"items":[{"instanceId":null,"widgetName":"greeting","zone":"main"}]}""")]
    [InlineData("""{"version":0,"items":[{"widgetName":"greeting","zone":"main","parameters":null}]}""")]
    [InlineData("""{"version":0,"items":[{"widgetName":"greeting","zone":"main","parameters":{"name":null}}]}""")]
    [InlineData("""{"version":0,"items":[{"widgetName":null,"zone":"main"}]}""")]
    [InlineData("""{"version":0,"items":[{"widgetName":"greeting","zone":null}]}""")]
    public async Task Null_fields_are_a_bad_request(string body)
    {
        await using var host = await WidgetTestSite.StartAsync();
        await host.Client.GetAsync("/signin?user=u1");
        var token = await SecurityTestSite.GetCsrfTokenAsync(host.Client);
        Assert.Equal(HttpStatusCode.BadRequest, (await PutJsonAsync(host.Client, token, body)).StatusCode);
    }
}
