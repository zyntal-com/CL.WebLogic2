using System.Net;
using System.Net.Http.Headers;
using System.Text;
using System.Text.Json;
using CL.WebLogic.Auth.Users;
using CL.WebLogic.Identity.Hosting;
using CL.WebLogic.Identity.Models;
using CL.WebLogic.Identity.Services;
using CL.WebLogic.Identity.Stores;
using CL.WebLogic.Hosting.Services;
using CL.WebLogic.Security.Pipeline;
using CL.WebLogic.Security.Tenancy;
using Microsoft.Extensions.DependencyInjection;

namespace CL.WebLogic.Identity.Tests;

public sealed class TenantProviderTests
{
    private const string TenantSecret = "tenant-secret-0123456789-0123456789-abc";
    private const string TenantRedirect = "https://crm.test/callback";

    private sealed class HostResolver : IWebTenantResolver
    {
        public ValueTask<string?> ResolveAsync(WebSecurityContext context, CancellationToken cancellationToken) =>
            ValueTask.FromResult<string?>(context.HttpContext.Request.Host.Host switch { "a.test" => "ta", "b.test" => "tb", _ => null });
    }

    private sealed class Issuers : IWebOidcIssuerResolver
    {
        public string? IssuerFor(string? tenantId) => tenantId switch { "ta" => "https://a.test", "tb" => "https://b.test", _ => null };
    }

    // The clients live outside the options, as apps created at run time would.
    private sealed class Clients : IWebOidcClientStore
    {
        public ValueTask<WebOidcClient?> FindAsync(string clientId, CancellationToken cancellationToken) => ValueTask.FromResult(clientId == "ta-crm"
            ? new WebOidcClient
            {
                ClientId = "ta-crm", TenantId = "ta", RedirectUris = [TenantRedirect], AllowedScopes = ["openid", "profile"], RequireConsent = false
            }.AddSecret(TenantSecret)
            : null);
    }

    private static Task<IdentityTestSite> StartAsync() => IdentityTestSite.StartAsync(configureWeb: web =>
    {
        web.UseTenantResolver<HostResolver>();
        web.UseOidcIssuerResolver<Issuers>();
        web.UseOidcClientStore<Clients>();
    });

    private static HttpClient On(IdentityTestSite site, string host)
    {
        var client = site.Host.CreateClient();
        client.DefaultRequestHeaders.Host = host;
        return client;
    }

    [Fact]
    public async Task Each_tenant_host_is_its_own_provider_with_its_own_issuer()
    {
        await using var site = await StartAsync();
        foreach (var host in new[] { "a.test", "b.test" })
        {
            using var discovery = JsonDocument.Parse(await On(site, host).GetStringAsync("/.well-known/openid-configuration"));
            Assert.Equal("https://" + host, discovery.RootElement.GetProperty("issuer").GetString());
            Assert.Equal("https://" + host + "/connect/token", discovery.RootElement.GetProperty("token_endpoint").GetString());
        }
    }

    [Fact]
    public async Task A_tenant_app_works_on_its_own_host_and_is_unknown_on_every_other()
    {
        await using var site = await StartAsync();
        var users = site.Host.Services.GetRequiredService<IWebUserStore>();
        await users.CreateAsync(new WebUser { Id = "ua", UserName = "ann", Email = "ann@a.test", EmailConfirmed = true, TenantId = "ta" }, CancellationToken.None);
        await users.CreateAsync(new WebUser { Id = "ub", UserName = "ben", Email = "ben@b.test", EmailConfirmed = true, TenantId = "tb" }, CancellationToken.None);
        var (verifier, challenge) = IdentityTestSite.Pkce();
        var url = IdentityTestSite.AuthorizeUrl(challenge, "openid profile", "ta-crm", TenantRedirect);

        var a = On(site, "a.test");
        Assert.Equal("signed in", await a.GetStringAsync("/test/login/ua"));
        var back = await IdentityTestSite.AuthorizeAsync(a, url);
        var query = IdentityTestSite.Query(back);
        Assert.Equal("https://a.test", query["iss"]);

        var b = On(site, "b.test");
        Assert.Equal("signed in", await b.GetStringAsync("/test/login/ub"));
        var elsewhere = await b.GetAsync(url);
        Assert.Equal(HttpStatusCode.BadRequest, elsewhere.StatusCode);
        Assert.Contains("The app is not known.", await elsewhere.Content.ReadAsStringAsync(), StringComparison.Ordinal);

        var exchange = new Dictionary<string, string>
        {
            ["grant_type"] = "authorization_code", ["code"] = query["code"], ["redirect_uri"] = TenantRedirect, ["code_verifier"] = verifier, ["client_id"] = "ta-crm"
        };
        var auth = new AuthenticationHeaderValue("Basic", Convert.ToBase64String(Encoding.UTF8.GetBytes("ta-crm:" + TenantSecret)));
        using var wrongHost = new HttpRequestMessage(HttpMethod.Post, "/connect/token") { Content = new FormUrlEncodedContent(exchange) };
        wrongHost.Headers.Authorization = auth;
        Assert.Equal(HttpStatusCode.Unauthorized, (await b.SendAsync(wrongHost)).StatusCode);

        using var rightHost = new HttpRequestMessage(HttpMethod.Post, "/connect/token") { Content = new FormUrlEncodedContent(exchange) };
        rightHost.Headers.Authorization = auth;
        var token = await a.SendAsync(rightHost);
        Assert.Equal(HttpStatusCode.OK, token.StatusCode);
        using var body = JsonDocument.Parse(await token.Content.ReadAsStringAsync());
        var access = body.RootElement.GetProperty("access_token").GetString()!;

        using var userinfoA = new HttpRequestMessage(HttpMethod.Get, "/connect/userinfo");
        userinfoA.Headers.Authorization = new AuthenticationHeaderValue("Bearer", access);
        Assert.Equal(HttpStatusCode.OK, (await On(site, "a.test").SendAsync(userinfoA)).StatusCode);

        // The same token is not valid at another tenant's provider (its issuer differs).
        using var userinfoB = new HttpRequestMessage(HttpMethod.Get, "/connect/userinfo");
        userinfoB.Headers.Authorization = new AuthenticationHeaderValue("Bearer", access);
        Assert.Equal(HttpStatusCode.Unauthorized, (await On(site, "b.test").SendAsync(userinfoB)).StatusCode);
    }

    private sealed class WorkerClients : IWebOidcClientStore
    {
        public ValueTask<WebOidcClient?> FindAsync(string clientId, CancellationToken cancellationToken) => ValueTask.FromResult(clientId == "ta-worker"
            ? new WebOidcClient { ClientId = "ta-worker", TenantId = "ta", AllowedScopes = ["payments"], GrantTypes = ["client_credentials"] }.AddSecret(TenantSecret)
            : null);
    }

    [Fact]
    public async Task An_opaque_token_of_one_tenant_is_not_valid_at_another() // security audit HIGH-11
    {
        await using var site = await IdentityTestSite.StartAsync(configureWeb: web =>
        {
            web.UseTenantResolver<HostResolver>();
            web.UseOidcIssuerResolver<Issuers>();
            web.UseOidcClientStore<WorkerClients>();
        });
        using var request = new HttpRequestMessage(HttpMethod.Post, "/connect/token")
        {
            Content = new FormUrlEncodedContent(new Dictionary<string, string> { ["grant_type"] = "client_credentials", ["scope"] = "payments" })
        };
        request.Headers.Authorization = new AuthenticationHeaderValue("Basic", Convert.ToBase64String(Encoding.UTF8.GetBytes("ta-worker:" + TenantSecret)));
        var response = await On(site, "a.test").SendAsync(request);
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        using var body = JsonDocument.Parse(await response.Content.ReadAsStringAsync());
        var token = body.RootElement.GetProperty("access_token").GetString()!;
        Assert.StartsWith("wlat_", token, StringComparison.Ordinal); // sensitive scope: opaque, found by hash alone

        async Task<HttpStatusCode> MeAsync(string host)
        {
            using var me = new HttpRequestMessage(HttpMethod.Get, "/test/me");
            me.Headers.Authorization = new AuthenticationHeaderValue("Bearer", token);
            return (await On(site, host).SendAsync(me)).StatusCode;
        }
        Assert.Equal(HttpStatusCode.OK, await MeAsync("a.test"));
        Assert.Equal(HttpStatusCode.Unauthorized, await MeAsync("b.test"));
    }

    [Fact]
    public async Task The_site_starts_without_PublicBaseUrl_when_each_tenant_has_an_issuer()
    {
        await using var site = await IdentityTestSite.StartAsync(configureWeb: web =>
        {
            web.UseTenantResolver<HostResolver>();
            web.UseOidcIssuerResolver<Issuers>();
        }, publicBaseUrl: "");
        using var discovery = JsonDocument.Parse(await On(site, "b.test").GetStringAsync("/.well-known/openid-configuration"));
        Assert.Equal("https://b.test", discovery.RootElement.GetProperty("issuer").GetString());
    }

    private sealed class LocalIssuers : IWebOidcIssuerResolver
    {
        public string? IssuerFor(string? tenantId) => tenantId is null ? null : "http://" + tenantId + ".localhost:5000";
    }

    [Fact]
    public async Task A_tenant_issuer_may_use_http_on_a_dot_localhost_name_for_development()
    {
        await using var site = await IdentityTestSite.StartAsync(configureWeb: web =>
        {
            web.UseTenantResolver<HostResolver>();
            web.UseOidcIssuerResolver<LocalIssuers>();
        }, publicBaseUrl: "");
        using var discovery = JsonDocument.Parse(await On(site, "a.test").GetStringAsync("/.well-known/openid-configuration"));
        Assert.Equal("http://ta.localhost:5000", discovery.RootElement.GetProperty("issuer").GetString());
    }

    [Fact]
    public async Task A_client_from_the_store_that_breaks_the_rules_is_ignored()
    {
        await using var site = await IdentityTestSite.StartAsync(configureWeb: web => web.UseOidcClientStore<BrokenClients>());
        var (_, challenge) = IdentityTestSite.Pkce();
        var browser = await site.BrowserAsync();
        var page = await browser.GetAsync(IdentityTestSite.AuthorizeUrl(challenge, "openid", "broken", "http://evil.test/cb"));
        Assert.Contains("The app is not known.", await page.Content.ReadAsStringAsync(), StringComparison.Ordinal);
    }

    private sealed class BrokenClients : IWebOidcClientStore
    {
        public ValueTask<WebOidcClient?> FindAsync(string clientId, CancellationToken cancellationToken) =>
            ValueTask.FromResult<WebOidcClient?>(new WebOidcClient { ClientId = "broken", RedirectUris = ["http://evil.test/cb"] }); // http redirect, no secret
    }
}
