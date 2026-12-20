using System.Net;
using System.Net.Http.Headers;
using System.Text;
using System.Text.Json;
using CL.WebLogic.Auth.Users;
using CL.WebLogic.Hosting.Services;
using CL.WebLogic.Identity.Hosting;
using CL.WebLogic.Identity.Services;
using CL.WebLogic.Identity.Stores;
using CL.WebLogic.Security.Jose;
using CL.WebLogic.Security.Pipeline;
using CL.WebLogic.Security.Tenancy;
using Microsoft.Extensions.DependencyInjection;

namespace CL.WebLogic.Identity.Tests;

// Security audit H2: a grant's tokens count only on the tenant and at the issuer it was issued on.
public sealed class GrantTenantTests
{
    private sealed class HostResolver : IWebTenantResolver
    {
        public ValueTask<string?> ResolveAsync(WebSecurityContext context, CancellationToken cancellationToken) =>
            ValueTask.FromResult<string?>(context.HttpContext.Request.Host.Host switch { "a.test" => "ta", "b.test" => "tb", _ => null });
    }

    private sealed class Issuers : IWebOidcIssuerResolver
    {
        public string? IssuerFor(string? tenantId) => tenantId switch { "ta" => "https://a.test", "tb" => "https://b.test", _ => null };
    }

    private static HttpClient On(IdentityTestSite site, string host)
    {
        var client = site.Host.CreateClient();
        client.DefaultRequestHeaders.Host = host;
        return client;
    }

    private static async Task<(HttpStatusCode Status, JsonElement Body)> PostAsync(IdentityTestSite site, string host, string path, Dictionary<string, string> form)
    {
        using var request = new HttpRequestMessage(HttpMethod.Post, path) { Content = new FormUrlEncodedContent(form) };
        request.Headers.Authorization = new AuthenticationHeaderValue("Basic", Convert.ToBase64String(Encoding.UTF8.GetBytes("app:" + IdentityTestSite.Secret)));
        var response = await On(site, host).SendAsync(request);
        var text = await response.Content.ReadAsStringAsync();
        return (response.StatusCode, text.Length == 0 ? default : JsonElement.Parse(text));
    }

    private static async Task<HttpStatusCode> GetAsync(IdentityTestSite site, string host, string path, string token)
    {
        using var request = new HttpRequestMessage(HttpMethod.Get, path);
        request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", token);
        return (await On(site, host).SendAsync(request)).StatusCode;
    }

    // Signs u1 in on host, approves the site-wide client "app" and returns the code and its verifier.
    private static async Task<(string Code, string Verifier)> AuthorizeOnAsync(IdentityTestSite site, string host, string scope, string user = "u1")
    {
        var browser = On(site, host);
        Assert.Equal("signed in", await browser.GetStringAsync("/test/login/" + user));
        var (verifier, challenge) = IdentityTestSite.Pkce();
        var back = await IdentityTestSite.AuthorizeAsync(browser, IdentityTestSite.AuthorizeUrl(challenge, scope));
        return (IdentityTestSite.Query(back)["code"], verifier);
    }

    private static Dictionary<string, string> Exchange(string code, string verifier) => new()
    {
        ["grant_type"] = "authorization_code", ["code"] = code, ["redirect_uri"] = IdentityTestSite.RedirectUri, ["code_verifier"] = verifier
    };

    [Fact]
    public async Task Without_an_issuer_resolver_tokens_of_one_tenant_are_refused_on_another()
    {
        await using var site = await IdentityTestSite.StartAsync(configureWeb: web => web.UseTenantResolver<HostResolver>());

        // A code issued on a.test cannot be redeemed on b.test.
        var (stolen, stolenVerifier) = await AuthorizeOnAsync(site, "a.test", "openid");
        var (wrongStatus, wrong) = await PostAsync(site, "b.test", "/connect/token", Exchange(stolen, stolenVerifier));
        Assert.Equal(HttpStatusCode.BadRequest, wrongStatus);
        Assert.Equal("invalid_grant", wrong.GetProperty("error").GetString());

        var (code, verifier) = await AuthorizeOnAsync(site, "a.test", "openid profile offline_access");
        var (status, tokens) = await PostAsync(site, "a.test", "/connect/token", Exchange(code, verifier));
        Assert.Equal(HttpStatusCode.OK, status);
        var access = tokens.GetProperty("access_token").GetString()!;
        var refresh = tokens.GetProperty("refresh_token").GetString()!;

        Assert.Equal(HttpStatusCode.OK, await GetAsync(site, "a.test", "/test/me", access));
        Assert.Equal(HttpStatusCode.OK, await GetAsync(site, "a.test", "/connect/userinfo", access));
        Assert.Equal(HttpStatusCode.Unauthorized, await GetAsync(site, "b.test", "/test/me", access));
        Assert.Equal(HttpStatusCode.Unauthorized, await GetAsync(site, "b.test", "/connect/userinfo", access));
        Assert.Equal(HttpStatusCode.Unauthorized, await GetAsync(site, "localhost", "/test/me", access));

        // Introspection, refresh and revocation on another tenant see nothing.
        var (_, introspected) = await PostAsync(site, "b.test", "/connect/introspect", new() { ["token"] = access });
        Assert.False(introspected.GetProperty("active").GetBoolean());
        var (_, refreshIntrospected) = await PostAsync(site, "b.test", "/connect/introspect", new() { ["token"] = refresh });
        Assert.False(refreshIntrospected.GetProperty("active").GetBoolean());
        var (refreshStatus, refused) = await PostAsync(site, "b.test", "/connect/token", new() { ["grant_type"] = "refresh_token", ["refresh_token"] = refresh });
        Assert.Equal(HttpStatusCode.BadRequest, refreshStatus);
        Assert.Equal("invalid_grant", refused.GetProperty("error").GetString());
        Assert.Equal(HttpStatusCode.OK, (await PostAsync(site, "b.test", "/connect/revoke", new() { ["token"] = refresh })).Status);

        // None of that harmed the grant on its own tenant.
        Assert.Equal(HttpStatusCode.OK, await GetAsync(site, "a.test", "/test/me", access));
        var (_, introspectedHere) = await PostAsync(site, "a.test", "/connect/introspect", new() { ["token"] = access });
        Assert.True(introspectedHere.GetProperty("active").GetBoolean());
        var (refreshedStatus, _) = await PostAsync(site, "a.test", "/connect/token", new() { ["grant_type"] = "refresh_token", ["refresh_token"] = refresh });
        Assert.Equal(HttpStatusCode.OK, refreshedStatus);
    }

    [Fact]
    public async Task A_site_wide_clients_tokens_work_on_the_tenant_they_were_issued_on_and_logout_tokens_carry_its_issuer()
    {
        await using var site = await IdentityTestSite.StartAsync(configureWeb: web =>
        {
            web.UseTenantResolver<HostResolver>();
            web.UseOidcIssuerResolver<Issuers>();
        });
        // A sensitive scope: an opaque token, found by its hash alone.
        var (code, verifier) = await AuthorizeOnAsync(site, "a.test", "openid payments");
        var (status, tokens) = await PostAsync(site, "a.test", "/connect/token", Exchange(code, verifier));
        Assert.Equal(HttpStatusCode.OK, status);
        var access = tokens.GetProperty("access_token").GetString()!;
        Assert.StartsWith("wlat_", access, StringComparison.Ordinal);

        Assert.Equal(HttpStatusCode.OK, await GetAsync(site, "a.test", "/test/me", access));
        Assert.Equal(HttpStatusCode.Unauthorized, await GetAsync(site, "localhost", "/test/me", access));
        Assert.Equal(HttpStatusCode.Unauthorized, await GetAsync(site, "b.test", "/test/me", access));

        // The back-channel logout token is signed as the issuer the user signed in to the app with.
        Assert.True(WebJwt.TryParse(tokens.GetProperty("id_token").GetString()!, out var idToken));
        Assert.Equal("https://a.test", idToken.Payload.GetProperty("iss").GetString());
        site.Host.Context.Events.Publish(new CL.WebLogic.Auth.Events.SecurityStampChangedEvent("u1"));
        await AuthorizationCodeFlowTests.WaitAsync(() => site.Sender.Messages.Count > 0);
        var logoutToken = Uri.UnescapeDataString(Encoding.UTF8.GetString(site.Sender.Messages[0].Body)["logout_token=".Length..]);
        Assert.True(WebJwt.TryParse(logoutToken, out var logout));
        Assert.Equal("https://a.test", logout.Payload.GetProperty("iss").GetString());
    }

    [Fact]
    public async Task A_grant_saved_by_an_earlier_version_falls_back_to_its_clients_tenant_and_the_users_tenant_still_counts()
    {
        await using var site = await IdentityTestSite.StartAsync(configureWeb: web => web.UseTenantResolver<HostResolver>());
        var users = site.Host.Services.GetRequiredService<IWebUserStore>();
        await users.CreateAsync(new WebUser { Id = "ua", UserName = "ann", Email = "ann@a.test", EmailConfirmed = true, TenantId = "ta" }, CancellationToken.None);
        var (code, verifier) = await AuthorizeOnAsync(site, "a.test", "openid", "ua");
        var (_, tokens) = await PostAsync(site, "a.test", "/connect/token", Exchange(code, verifier));
        var access = tokens.GetProperty("access_token").GetString()!;

        // Rewrite the grant as an earlier version stored it: no tenant, no issuer.
        Assert.True(WebJwt.TryParse(access, out var jwt));
        var store = site.Host.Services.GetRequiredService<IWebOidcGrantStore>();
        var grant = (await store.FindGrantAsync(jwt.Payload.GetProperty("grant_id").GetString()!, CancellationToken.None))!;
        Assert.Equal("ta", grant.TenantId);
        Assert.Equal(IdentityTestSite.Issuer, grant.Issuer);
        await store.SaveGrantAsync(grant with { TenantId = null, Issuer = null }, CancellationToken.None);

        // The site-wide client lets it pass the grant check; the bearer handler still refuses the user's token on
        // another tenant's host.
        Assert.Equal(HttpStatusCode.OK, await GetAsync(site, "a.test", "/test/me", access));
        Assert.Equal(HttpStatusCode.Unauthorized, await GetAsync(site, "b.test", "/test/me", access));
    }
}
