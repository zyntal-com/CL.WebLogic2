using System.Net;
using CL.WebLogic.Results;
using CL.WebLogic.Routing.Services;
using CL.WebLogic.Security.Sessions;
using CL.WebLogic.Testing.Services;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;

namespace CL.WebLogic.IntegrationTests.Security;

/// <summary>
/// Security audit L8: requests no endpoint matched skipped the Endpoint phase, so app middleware after
/// UseCodeLogicWebLogic saw the signed-in user with no CSRF check and only Kestrel's body limit.
/// </summary>
public sealed class EndpointlessRequestTests
{
    // No WebLogic fallback route (SecurityTestSite maps one), so /raw matches no endpoint.
    private static Task<WebLogicTestHost> StartAsync() =>
        WebLogicTestHost.StartAsync(new WebLogicTestHostOptions
        {
            ConfigureWebLogic = web => web.AddContributor(new DelegateContributor(b => b.MapPage("/signin", async (r, ct) =>
            {
                await r.GetRequiredService<WebSessionManager>().SignInAsync(r.Security, new WebSignIn { UserId = r.GetQuery("user") ?? "u1" }, ct);
                return WebResult.Text("signed-in");
            }).AllowAnonymous())),
            ConfigureApp = app => app.MapWhen(c => c.Request.Path.StartsWithSegments("/raw"), branch => branch.Run(async c =>
            {
                using var reader = new StreamReader(c.Request.Body);
                var body = await reader.ReadToEndAsync(c.RequestAborted);
                await c.Response.WriteAsync((c.GetEndpoint() is null ? "no-endpoint " : "endpoint ") + (c.User.FindFirst(System.Security.Claims.ClaimTypes.NameIdentifier)?.Value ?? "anon") + " " + body.Length, c.RequestAborted);
            }))
        });

    [Fact]
    public async Task Regression_Unsafe_requests_with_the_session_need_a_csrf_token()
    {
        await using var host = await StartAsync();
        await host.Client.GetAsync("/signin?user=alice");

        Assert.StartsWith("no-endpoint alice", await host.Client.GetStringAsync("/raw"));
        Assert.Equal(HttpStatusCode.Forbidden, (await host.Client.PostAsync("/raw", new StringContent("x"))).StatusCode);

        using var request = new HttpRequestMessage(HttpMethod.Post, "/raw") { Content = new StringContent("x") };
        request.Headers.Add("X-CSRF-Token", await SecurityTestSite.GetCsrfTokenAsync(host.Client));
        using var allowed = await host.Client.SendAsync(request);
        Assert.Equal("no-endpoint alice 1", await allowed.Content.ReadAsStringAsync());
    }

    [Fact]
    public async Task Cookieless_posts_404s_and_reads_are_unchanged()
    {
        await using var host = await StartAsync();

        Assert.Equal("no-endpoint anon 1", await (await host.CreateClient().PostAsync("/raw", new StringContent("x"))).Content.ReadAsStringAsync());
        Assert.Equal(HttpStatusCode.OK, (await host.Client.GetAsync("/raw")).StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, (await host.Client.GetAsync("/no-such-page")).StatusCode);
    }

    [Fact]
    public async Task Regression_The_configured_body_limit_applies()
    {
        await using var host = await StartAsync();

        using var response = await host.CreateClient().PostAsync("/raw", new ByteArrayContent(new byte[2 * 1024 * 1024]));

        Assert.Equal(HttpStatusCode.RequestEntityTooLarge, response.StatusCode);
    }
}
