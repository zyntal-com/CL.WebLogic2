using System.Net;

namespace CL.WebLogic.Identity.Tests;

// Security audit L11: max_age=0 must be satisfiable, and a huge max_age must not be a server error.
public sealed class MaxAgeTests
{
    [Fact]
    public async Task Max_age_zero_is_satisfied_by_the_sign_in_it_asks_for()
    {
        await using var site = await IdentityTestSite.StartAsync();
        var browser = await site.BrowserAsync();
        var (_, challenge) = IdentityTestSite.Pkce();
        site.Clock.Advance(TimeSpan.FromMinutes(5));

        var response = await browser.GetAsync(IdentityTestSite.AuthorizeUrl(challenge, extra: "&max_age=0"));
        Assert.Equal(HttpStatusCode.Redirect, response.StatusCode);
        var login = response.Headers.Location!.OriginalString;
        Assert.Contains("reauth=1", login, StringComparison.Ordinal);
        var returnUrl = Uri.UnescapeDataString(login.Split("returnUrl=")[1]);

        // Signing in takes a moment, and so does coming back.
        site.Clock.Advance(TimeSpan.FromSeconds(5));
        Assert.Equal("signed in", await browser.GetStringAsync("/test/login/u1"));
        site.Clock.Advance(TimeSpan.FromSeconds(2));
        var back = await IdentityTestSite.AuthorizeAsync(browser, returnUrl);
        Assert.True(IdentityTestSite.Query(back).ContainsKey("code"), back.Query);
    }

    [Fact]
    public async Task Max_age_zero_for_a_signed_out_user_works_after_signing_in()
    {
        await using var site = await IdentityTestSite.StartAsync();
        var browser = await site.BrowserAsync(userId: null);
        var (_, challenge) = IdentityTestSite.Pkce();

        var response = await browser.GetAsync(IdentityTestSite.AuthorizeUrl(challenge, extra: "&max_age=0"));
        var returnUrl = Uri.UnescapeDataString(response.Headers.Location!.OriginalString.Split("returnUrl=")[1]);
        site.Clock.Advance(TimeSpan.FromSeconds(5));
        Assert.Equal("signed in", await browser.GetStringAsync("/test/login/u1"));
        site.Clock.Advance(TimeSpan.FromSeconds(2));
        var back = await IdentityTestSite.AuthorizeAsync(browser, returnUrl);
        Assert.True(IdentityTestSite.Query(back).ContainsKey("code"), back.Query);
    }

    [Fact]
    public async Task An_old_sign_in_still_needs_a_new_one_for_a_short_max_age()
    {
        await using var site = await IdentityTestSite.StartAsync();
        var browser = await site.BrowserAsync();
        var (_, challenge) = IdentityTestSite.Pkce();
        site.Clock.Advance(TimeSpan.FromMinutes(5));
        var response = await browser.GetAsync(IdentityTestSite.AuthorizeUrl(challenge, extra: "&max_age=60"));
        Assert.Equal(HttpStatusCode.Redirect, response.StatusCode);
        var returnUrl = Uri.UnescapeDataString(response.Headers.Location!.OriginalString.Split("returnUrl=")[1]);

        // Coming back without signing in again is refused.
        var refused = await browser.GetAsync(returnUrl);
        Assert.Equal("login_required", IdentityTestSite.Query(refused.Headers.Location!)["error"]);
    }

    [Theory]
    [InlineData("99999999999999")]
    [InlineData("9223372036854775807")]
    public async Task A_huge_max_age_is_an_invalid_request_not_a_server_error(string maxAge)
    {
        await using var site = await IdentityTestSite.StartAsync();
        var browser = await site.BrowserAsync();
        var (_, challenge) = IdentityTestSite.Pkce();
        var response = await browser.GetAsync(IdentityTestSite.AuthorizeUrl(challenge, extra: "&max_age=" + maxAge));
        Assert.Equal(HttpStatusCode.Redirect, response.StatusCode);
        Assert.Equal("invalid_request", IdentityTestSite.Query(response.Headers.Location!)["error"]);
    }
}
