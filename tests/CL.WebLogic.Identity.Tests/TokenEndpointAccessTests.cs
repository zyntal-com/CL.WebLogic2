using System.Net;
using System.Text.Json;
using CL.WebLogic.Auth.Handlers;
using CL.WebLogic.Hosting.Services;
using CL.WebLogic.Identity.Models;
using CL.WebLogic.Security.Jose;
using CL.WebLogic.Testing.Services;
using Microsoft.Extensions.DependencyInjection;

namespace CL.WebLogic.Identity.Tests;

// Who may learn about a token: introspection (HIGH-11) and userinfo (L10).
public sealed class TokenEndpointAccessTests
{
    private const string ResourceSecret = "resource-secret-0123456789-0123456789-ab";

    private static async Task<bool> ActiveAsync(IdentityTestSite site, string token, string clientId, string secret)
    {
        var response = await site.PostClientAsync("/connect/introspect", new() { ["token"] = token }, clientId, secret);
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        using var body = JsonDocument.Parse(await response.Content.ReadAsStringAsync());
        return body.RootElement.GetProperty("active").GetBoolean();
    }

    [Fact]
    public async Task A_client_introspects_its_own_tokens_and_only_an_allowed_resource_server_sees_others()
    {
        await using var site = await IdentityTestSite.StartAsync(idp => idp.AddClient(new WebOidcClient
        {
            ClientId = "resource", AllowedScopes = ["orders:read"], GrantTypes = ["client_credentials"], MayIntrospectAnyToken = true
        }.AddSecret(ResourceSecret)));
        var tokens = await site.SignInAppAsync(await site.BrowserAsync(), "openid orders:read");
        var access = tokens.GetProperty("access_token").GetString()!;

        Assert.True(await ActiveAsync(site, access, "app", IdentityTestSite.Secret));
        Assert.False(await ActiveAsync(site, access, "worker", IdentityTestSite.ApiSecret)); // another confidential client
        Assert.True(await ActiveAsync(site, access, "resource", ResourceSecret));
    }

    [Fact]
    public async Task Userinfo_ignores_grant_claims_in_a_bearer_token_of_another_issuer()
    {
        using var external = new WebTestTokenIssuer("https://other-idp.test");
        await using var site = await IdentityTestSite.StartAsync(configureWeb: web =>
        {
            web.AddJwtBearer(new WebJwtBearerOptions { Authority = external.Issuer, Audience = "https://api.test" });
            web.Services.AddHttpClient(WebOidcMetadata.HttpClientName)
                .ConfigurePrimaryHttpMessageHandler(() => external).SetHandlerLifetime(Timeout.InfiniteTimeSpan);
        });
        var tokens = await site.SignInAppAsync(await site.BrowserAsync(), "openid profile email");
        var access = tokens.GetProperty("access_token").GetString()!;
        Assert.True(WebJwt.TryParse(access, out var jwt));
        var grantId = jwt.Payload.GetProperty("grant_id").GetString()!;

        // The provider's own token is answered.
        var own = await site.GetWithTokenAsync("/connect/userinfo", access);
        Assert.Equal(HttpStatusCode.OK, own.StatusCode);
        Assert.Contains("ada@example.test", await own.Content.ReadAsStringAsync(), StringComparison.Ordinal);

        // A token another issuer signed, naming that grant, is not.
        var forged = external.CreateToken("attacker", "https://api.test",
            new { grant_id = grantId, client_id = "app", scope = "openid profile email" }, now: site.Clock.GetUtcNow());
        Assert.StartsWith("bearer|attacker|", await (await site.GetWithTokenAsync("/test/me", forged)).Content.ReadAsStringAsync(), StringComparison.Ordinal);
        var response = await site.GetWithTokenAsync("/connect/userinfo", forged);
        Assert.Equal(HttpStatusCode.Unauthorized, response.StatusCode);
        Assert.DoesNotContain("ada@example.test", await response.Content.ReadAsStringAsync(), StringComparison.Ordinal);
    }
}
