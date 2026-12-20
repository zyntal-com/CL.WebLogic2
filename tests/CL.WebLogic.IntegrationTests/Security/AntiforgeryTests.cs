using System.Net;
using CL.WebLogic.Configuration.Models;
using CL.WebLogic.Hosting.Services;
using CL.WebLogic.Results;
using CL.WebLogic.Routing.Models;
using CL.WebLogic.Routing.Services;
using CL.WebLogic.Testing.Services;
using Microsoft.Extensions.DependencyInjection;

namespace CL.WebLogic.IntegrationTests.Security;

public sealed class AntiforgeryTests
{
    [Fact]
    public async Task Regression_AnonymousPostWithoutToken_IsRejected()
    {
        await using var host = await SecurityTestSite.StartAsync();

        var response = await host.Client.PostAsync("/submit", new StringContent("{}"));

        Assert.Equal(HttpStatusCode.Forbidden, response.StatusCode);
    }

    [Fact]
    public async Task Regression_FallbackPostWithoutToken_IsRejected()
    {
        await using var host = await SecurityTestSite.StartAsync();

        var response = await host.Client.PostAsync("/anything/here", new StringContent("x"));

        Assert.Equal(HttpStatusCode.Forbidden, response.StatusCode);
    }

    [Fact]
    public async Task PostWithToken_FromPreSessionCookie_IsAccepted()
    {
        await using var host = await SecurityTestSite.StartAsync();
        var token = await SecurityTestSite.GetCsrfTokenAsync(host.Client);

        var response = await SecurityTestSite.PostWithTokenAsync(host.Client, "/submit", token);

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        Assert.Equal("submitted", await response.Content.ReadAsStringAsync());
    }

    [Fact]
    public async Task FormFieldToken_IsAccepted()
    {
        await using var host = await SecurityTestSite.StartAsync();
        var token = await SecurityTestSite.GetCsrfTokenAsync(host.Client);

        var response = await host.Client.PostAsync("/submit", new FormUrlEncodedContent([new("__wl_csrf", token), new("name", "x")]));

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
    }

    [Fact]
    public async Task Tokens_AreMaskedPerIssue_ButAllValidate()
    {
        await using var host = await SecurityTestSite.StartAsync();
        var first = await SecurityTestSite.GetCsrfTokenAsync(host.Client);
        var second = await SecurityTestSite.GetCsrfTokenAsync(host.Client);

        Assert.NotEqual(first, second);
        Assert.Equal(HttpStatusCode.OK, (await SecurityTestSite.PostWithTokenAsync(host.Client, "/submit", first)).StatusCode);
        Assert.Equal(HttpStatusCode.OK, (await SecurityTestSite.PostWithTokenAsync(host.Client, "/submit", second)).StatusCode);
    }

    [Fact]
    public async Task TokenOfAnotherBrowser_IsRejected()
    {
        await using var host = await SecurityTestSite.StartAsync();
        var attackerToken = await SecurityTestSite.GetCsrfTokenAsync(host.CreateClient());
        await SecurityTestSite.GetCsrfTokenAsync(host.Client); // victim has their own pre-session cookie

        var response = await SecurityTestSite.PostWithTokenAsync(host.Client, "/submit", attackerToken);

        Assert.Equal(HttpStatusCode.Forbidden, response.StatusCode);
    }

    [Fact]
    public async Task TokensIssuedBeforeSignIn_StopWorkingAfterIt()
    {
        await using var host = await SecurityTestSite.StartAsync();
        var anonymousToken = await SecurityTestSite.GetCsrfTokenAsync(host.Client);

        await host.Client.GetAsync("/signin?user=alice");

        Assert.Equal(HttpStatusCode.Forbidden, (await SecurityTestSite.PostWithTokenAsync(host.Client, "/submit", anonymousToken)).StatusCode);
        var freshToken = await SecurityTestSite.GetCsrfTokenAsync(host.Client);
        Assert.Equal(HttpStatusCode.OK, (await SecurityTestSite.PostWithTokenAsync(host.Client, "/submit", freshToken)).StatusCode);
    }

    [Fact]
    public async Task A_kept_pre_sign_in_cookie_and_its_token_do_not_work_for_a_signed_in_session() // security audit HIGH-06
    {
        await using var host = await SecurityTestSite.StartAsync();
        using var browser = new HttpClient(new HttpClientHandler { UseCookies = false, AllowAutoRedirect = false }) { BaseAddress = host.BaseAddress };
        var cookies = new Dictionary<string, string>(StringComparer.Ordinal);
        async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request)
        {
            if (cookies.Count > 0)
                request.Headers.Add("Cookie", string.Join("; ", cookies.Select(c => c.Key + "=" + c.Value)));
            var response = await browser.SendAsync(request);
            foreach (var header in response.Headers.TryGetValues("Set-Cookie", out var values) ? values : [])
            {
                var pair = header.Split(';')[0].Split('=', 2);
                if (pair[1].Length > 0)
                    cookies[pair[0]] = pair[1];
            }
            return response;
        }

        var csrf = await SendAsync(new HttpRequestMessage(HttpMethod.Get, "/_weblogic/csrf"));
        var anonymousToken = System.Text.Json.JsonElement.Parse(await csrf.Content.ReadAsStringAsync()).GetProperty("token").GetString()!;
        await SendAsync(new HttpRequestMessage(HttpMethod.Get, "/signin?user=alice")); // the deletion of the pre-session cookie is ignored above

        var post = new HttpRequestMessage(HttpMethod.Post, "/submit") { Content = new StringContent("{}") };
        post.Headers.Add("X-CSRF-Token", anonymousToken);
        Assert.Equal(HttpStatusCode.Forbidden, (await SendAsync(post)).StatusCode);
    }

    [Theory]
    [InlineData("Origin", "https://evil.test")]
    [InlineData("Referer", "https://evil.test/page")]
    [InlineData("Sec-Fetch-Site", "cross-site")]
    public async Task CrossSiteRequests_AreRejected_EvenWithAValidToken(string header, string value)
    {
        await using var host = await SecurityTestSite.StartAsync();
        var token = await SecurityTestSite.GetCsrfTokenAsync(host.Client);

        var request = new HttpRequestMessage(HttpMethod.Post, "/submit") { Content = new StringContent("{}") };
        request.Headers.Add("X-CSRF-Token", token);
        request.Headers.Add(header, value);

        Assert.Equal(HttpStatusCode.Forbidden, (await host.Client.SendAsync(request)).StatusCode);
    }

    [Fact]
    public async Task SiteOrigin_IsAccepted()
    {
        await using var host = await SecurityTestSite.StartAsync(c => c.SiteOrigins.Add("https://admin.example.test"));
        var token = await SecurityTestSite.GetCsrfTokenAsync(host.Client);

        Assert.Equal(HttpStatusCode.OK, (await PostAsync(host, "/submit", token, "https://admin.example.test")).StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden, (await PostAsync(host, "/submit", token, "https://evil.example.test")).StatusCode);
    }

    [Fact]
    public async Task PublicBaseUrl_IsASiteOrigin()
    {
        await using var host = await SecurityTestSite.StartAsync(c => c.PublicBaseUrl = "https://www.example.test");
        var token = await SecurityTestSite.GetCsrfTokenAsync(host.Client);

        Assert.Equal(HttpStatusCode.OK, (await PostAsync(host, "/submit", token, "https://www.example.test")).StatusCode);
    }

    [Fact]
    public async Task CredentialedCorsOrigins_AreTrusted_OnlyOnTheirRoutes()
    {
        await using var host = await SecurityTestSite.StartAsync(web: w => w
            .AddCorsPolicy("spa", p => p.WithOrigins("https://app.example.test").AllowCredentials().WithMethods("POST"))
            .AddContributor(new DelegateContributor(b => b.MapApi("/spa/save", (_, _) => new ValueTask<WebResult>(WebResult.Text("saved")), "POST")
                .AllowAnonymous().WithCors("spa")), new WebContributorDescriptor { Id = "tests.cors", Name = "CORS" }));
        var token = await SecurityTestSite.GetCsrfTokenAsync(host.Client);

        Assert.Equal(HttpStatusCode.OK, (await PostAsync(host, "/spa/save", token, "https://app.example.test", crossSite: true)).StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden, (await PostAsync(host, "/submit", token, "https://app.example.test", crossSite: true)).StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden, (await PostAsync(host, "/spa/save", "wrong", "https://app.example.test", crossSite: true)).StatusCode);
    }

    [Fact]
    public async Task A_route_naming_an_unknown_cors_policy_stops_startup()
    {
        var error = await Assert.ThrowsAnyAsync<Exception>(() => SecurityTestSite.StartAsync(web: w => w.AddContributor(
            new DelegateContributor(b => b.MapApi("/x", (_, _) => new ValueTask<WebResult>(WebResult.Text("x"))).AllowAnonymous().WithCors("typo")),
            new WebContributorDescriptor { Id = "tests.cors-typo", Name = "CORS typo" })));
        Assert.Contains("typo", error.ToString());
    }

    [Fact]
    public void Unsafe_credentialed_cors_policies_are_refused()
    {
        var web = new WebLogicBuilder(new ServiceCollection());
        Assert.Throws<InvalidOperationException>(() => web.AddCorsPolicy("a", p => p.SetIsOriginAllowed(_ => true).AllowCredentials()));
        Assert.Throws<InvalidOperationException>(() => web.AddCorsPolicy("b", p => p.WithOrigins("http://app.example.test").AllowCredentials()));
        Assert.Throws<InvalidOperationException>(() => web.AddCorsPolicy("d", p => p.WithOrigins("https://app.example.test").SetIsOriginAllowed(_ => true).AllowCredentials())); // security audit LOW-05
        web.AddCorsPolicy("c", p => p.WithOrigins("https://app.example.test").AllowCredentials());
        Assert.Throws<InvalidOperationException>(() => web.AddCorsPolicy("c", p => p.WithOrigins("https://other.example.test")));
    }

    [Fact]
    public void The_removed_trusted_origins_setting_names_its_replacement()
    {
        var config = new WebLogicConfig();
#pragma warning disable CS0618
        config.Security.Csrf.TrustedOrigins.Add("https://admin.example.test");
#pragma warning restore CS0618
        Assert.Contains(config.Validate().Errors, e => e.Contains("SiteOrigins", StringComparison.Ordinal));

        var origins = new WebLogicConfig { SiteOrigins = ["http://admin.example.test", "https://ok.example.test/path", "http://localhost:5173"] };
        var errors = origins.Validate().Errors;
        Assert.Contains(errors, e => e.Contains("http://admin.example.test", StringComparison.Ordinal));
        Assert.Contains(errors, e => e.Contains("/path", StringComparison.Ordinal));
        Assert.DoesNotContain(errors, e => e.Contains("'http://localhost:5173'", StringComparison.Ordinal));
    }

    private static async Task<HttpResponseMessage> PostAsync(WebLogicTestHost host, string path, string token, string origin, bool crossSite = false)
    {
        var request = new HttpRequestMessage(HttpMethod.Post, path) { Content = new StringContent("{}") };
        request.Headers.Add("X-CSRF-Token", token);
        request.Headers.Add("Origin", origin);
        if (crossSite)
            request.Headers.Add("Sec-Fetch-Site", "cross-site");
        return await host.Client.SendAsync(request);
    }

    [Fact]
    public async Task AllowCrossSitePost_IsExempt() =>
        Assert.Equal(HttpStatusCode.OK, (await (await SecurityTestSite.StartAsync()).Client.PostAsync("/hook", new StringContent("{}"))).StatusCode);

    [Fact]
    public async Task AllowCrossSitePost_still_needs_the_token_when_the_browser_sends_the_session() // security audit LOW-02
    {
        await using var host = await SecurityTestSite.StartAsync();
        var token = await SecurityTestSite.GetCsrfTokenAsync(host.Client); // the client now holds the site's cookies

        var forged = new HttpRequestMessage(HttpMethod.Post, "/hook") { Content = new StringContent("{}") };
        forged.Headers.Add("Origin", "https://evil.test");
        forged.Headers.Add("Sec-Fetch-Site", "cross-site");
        Assert.Equal(HttpStatusCode.Forbidden, (await host.Client.SendAsync(forged)).StatusCode);

        var withToken = new HttpRequestMessage(HttpMethod.Post, "/hook") { Content = new StringContent("{}") };
        withToken.Headers.Add("Origin", "https://partner.test");
        withToken.Headers.Add("Sec-Fetch-Site", "cross-site");
        withToken.Headers.Add("X-CSRF-Token", token);
        Assert.Equal(HttpStatusCode.OK, (await host.Client.SendAsync(withToken)).StatusCode); // the origin checks stay off

        var server = host.CreateClient(); // a webhook sender: no cookies, no token
        var hook = new HttpRequestMessage(HttpMethod.Post, "/hook") { Content = new StringContent("{}") };
        hook.Headers.Add("Origin", "https://partner.test");
        Assert.Equal(HttpStatusCode.OK, (await server.SendAsync(hook)).StatusCode);
    }

    [Fact]
    public async Task CsrfEndpoint_IsNotCacheable()
    {
        await using var host = await SecurityTestSite.StartAsync();

        var response = await host.Client.GetAsync("/_weblogic/csrf");

        Assert.Contains("no-store", response.Headers.CacheControl?.ToString());
    }

    [Fact]
    public async Task Regression_A_page_with_a_csrf_token_is_no_store_even_if_the_handler_asked_for_caching()
    {
        // Security review: a handler's Cache-Control won, so a CDN could share one visitor's token.
        await using var host = await SecurityTestSite.StartAsync();

        var response = await host.Client.GetAsync("/cached-form");

        Assert.Equal("no-store", response.Headers.CacheControl?.ToString());
    }
}
