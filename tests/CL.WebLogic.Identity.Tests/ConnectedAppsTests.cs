using System.Net;
using CL.WebLogic.Identity.Services;
using Microsoft.Extensions.DependencyInjection;

namespace CL.WebLogic.Identity.Tests;

public sealed class ConnectedAppsTests
{
    [Fact]
    public async Task A_connected_app_is_listed_and_disconnecting_it_ends_its_tokens_and_approval()
    {
        await using var site = await IdentityTestSite.StartAsync();
        var apps = site.Host.Services.GetRequiredService<WebOidcConnectedApps>();
        var browser = await site.BrowserAsync();
        Assert.Empty(await apps.ListAsync("u1", default));

        var tokens = await site.SignInAppAsync(browser, "openid profile offline_access");
        var access = tokens.GetProperty("access_token").GetString()!;
        var refresh = tokens.GetProperty("refresh_token").GetString()!;

        var app = Assert.Single(await apps.ListAsync("u1", default));
        Assert.Equal(("app", "The app"), (app.ClientId, app.Name));
        Assert.Contains("See your name", app.Permissions);

        // Nobody else sees it or can take it away.
        Assert.Empty(await apps.ListAsync("u2", default));
        Assert.False(await apps.RevokeAsync("u2", "app", default));
        Assert.Equal(HttpStatusCode.OK, (await site.GetWithTokenAsync("/test/me", access)).StatusCode);

        Assert.True(await apps.RevokeAsync("u1", "app", default));
        Assert.Empty(await apps.ListAsync("u1", default));
        Assert.False(await apps.RevokeAsync("u1", "app", default));
        Assert.Equal(HttpStatusCode.Unauthorized, (await site.GetWithTokenAsync("/test/me", access)).StatusCode);
        var (status, _) = await site.TokenAsync(new() { ["grant_type"] = "refresh_token", ["refresh_token"] = refresh, ["client_id"] = "app" });
        Assert.Equal(HttpStatusCode.BadRequest, status);

        // The approval page is back.
        var (_, challenge) = IdentityTestSite.Pkce();
        var page = await browser.GetAsync(IdentityTestSite.AuthorizeUrl(challenge));
        Assert.Equal(HttpStatusCode.OK, page.StatusCode);
    }
}
