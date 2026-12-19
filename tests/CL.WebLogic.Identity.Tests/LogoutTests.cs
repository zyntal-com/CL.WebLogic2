using System.Net;
using System.Text;
using CL.WebLogic.Security.Jose;

namespace CL.WebLogic.Identity.Tests;

public sealed class LogoutTests
{
    [Fact]
    public async Task Logout_with_an_id_token_hint_signs_out_at_once_and_sends_a_logout_token_with_the_sid()
    {
        await using var site = await IdentityTestSite.StartAsync();
        var browser = await site.BrowserAsync();
        var tokens = await site.SignInAppAsync(browser);
        var idToken = tokens.GetProperty("id_token").GetString()!;
        Assert.True(WebJwt.TryParse(idToken, out var id));
        var sid = id.Payload.GetProperty("sid").GetString();

        var response = await browser.GetAsync("/connect/endsession?id_token_hint=" + idToken + "&post_logout_redirect_uri="
            + Uri.EscapeDataString("https://app.test/bye") + "&state=bye-1");
        Assert.Equal(HttpStatusCode.Redirect, response.StatusCode);
        Assert.Equal("https://app.test/bye?state=bye-1", response.Headers.Location!.AbsoluteUri);
        Assert.Equal("anonymous", await browser.GetStringAsync("/test/me"));

        await AuthorizationCodeFlowTests.WaitAsync(() => site.Sender.Messages.Count > 0);
        var message = Assert.Single(site.Sender.Messages);
        var logoutToken = Uri.UnescapeDataString(Encoding.UTF8.GetString(message.Body)["logout_token=".Length..]);
        Assert.True(WebJwt.TryParse(logoutToken, out var logout));
        Assert.Equal("logout+jwt", logout.Header.GetProperty("typ").GetString());
        Assert.Equal(sid, logout.Payload.GetProperty("sid").GetString());
        Assert.Equal("app", logout.Payload.GetProperty("aud").GetString());
        Assert.True(logout.Payload.GetProperty("events").TryGetProperty("http://schemas.openid.net/event/backchannel-logout", out _));

        // The sign-in's grant (no offline_access) ended with it.
        Assert.Equal(HttpStatusCode.Unauthorized, (await site.GetWithTokenAsync("/test/me", tokens.GetProperty("access_token").GetString()!)).StatusCode);
    }

    [Fact]
    public async Task Logout_without_a_hint_asks_first_and_unregistered_return_addresses_are_refused()
    {
        await using var site = await IdentityTestSite.StartAsync();
        var browser = await site.BrowserAsync();

        var unregistered = await browser.GetAsync("/connect/endsession?client_id=app&post_logout_redirect_uri=" + Uri.EscapeDataString("https://evil.test/"));
        Assert.Equal(HttpStatusCode.BadRequest, unregistered.StatusCode);

        var page = await browser.GetAsync("/connect/endsession?client_id=app&post_logout_redirect_uri=" + Uri.EscapeDataString("https://app.test/bye"));
        Assert.Equal(HttpStatusCode.OK, page.StatusCode);
        var html = await page.Content.ReadAsStringAsync();
        Assert.Contains("Sign out?", html, StringComparison.Ordinal);
        Assert.StartsWith("session|u1", await browser.GetStringAsync("/test/me"), StringComparison.Ordinal);

        // A cross-site form without the CSRF token cannot sign the user out.
        var forged = await browser.PostAsync("/connect/endsession/confirm", new FormUrlEncodedContent(new Dictionary<string, string>
        {
            ["request"] = IdentityTestSite.Field(html, "request"), ["decision"] = "signout"
        }));
        Assert.Equal(HttpStatusCode.Forbidden, forged.StatusCode);

        var confirmed = await browser.PostAsync("/connect/endsession/confirm", new FormUrlEncodedContent(new Dictionary<string, string>
        {
            ["__wl_csrf"] = IdentityTestSite.Field(html, "__wl_csrf"), ["request"] = IdentityTestSite.Field(html, "request"), ["decision"] = "signout"
        }));
        Assert.Equal(HttpStatusCode.Redirect, confirmed.StatusCode);
        Assert.Equal("https://app.test/bye", confirmed.Headers.Location!.AbsoluteUri);
        Assert.Equal("anonymous", await browser.GetStringAsync("/test/me"));
    }
}
