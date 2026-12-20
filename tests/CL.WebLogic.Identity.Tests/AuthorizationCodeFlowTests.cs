using System.Net;
using System.Text.Json;
using CL.WebLogic.Identity.Services;
using CL.WebLogic.Identity.Stores;
using CL.WebLogic.Security.Jose;
using Microsoft.Extensions.DependencyInjection;

namespace CL.WebLogic.Identity.Tests;

public sealed class AuthorizationCodeFlowTests
{
    private static async Task<IReadOnlyList<WebJsonWebKey>> KeysAsync(IdentityTestSite site)
    {
        using var jwks = JsonDocument.Parse(await site.Host.Client.GetStringAsync("/.well-known/jwks.json"));
        return [.. jwks.RootElement.GetProperty("keys").EnumerateArray().Select(k => WebJsonWebKey.FromJson(k)!)];
    }

    [Fact]
    public async Task Discovery_lists_the_endpoints_and_the_keys_are_es256()
    {
        await using var site = await IdentityTestSite.StartAsync();
        using var discovery = JsonDocument.Parse(await site.Host.Client.GetStringAsync("/.well-known/openid-configuration"));
        var root = discovery.RootElement;
        Assert.Equal(IdentityTestSite.Issuer, root.GetProperty("issuer").GetString());
        Assert.Equal(IdentityTestSite.Issuer + "/connect/token", root.GetProperty("token_endpoint").GetString());
        Assert.Equal(IdentityTestSite.Issuer + "/connect/par", root.GetProperty("pushed_authorization_request_endpoint").GetString());
        Assert.Equal(["S256"], root.GetProperty("code_challenge_methods_supported").EnumerateArray().Select(e => e.GetString()));
        Assert.True(root.GetProperty("authorization_response_iss_parameter_supported").GetBoolean());
        Assert.Contains("orders:read", root.GetProperty("scopes_supported").EnumerateArray().Select(e => e.GetString()));

        using var jwks = JsonDocument.Parse(await site.Host.Client.GetStringAsync("/.well-known/jwks.json"));
        var key = Assert.Single(jwks.RootElement.GetProperty("keys").EnumerateArray());
        Assert.Equal("ES256", key.GetProperty("alg").GetString());
        Assert.False(key.TryGetProperty("d", out _));
    }

    [Fact]
    public async Task The_code_flow_issues_verifiable_tokens_and_consent_is_asked_once()
    {
        await using var site = await IdentityTestSite.StartAsync();
        var browser = await site.BrowserAsync();
        var (verifier, challenge) = IdentityTestSite.Pkce();

        var back = await IdentityTestSite.AuthorizeAsync(browser, IdentityTestSite.AuthorizeUrl(challenge));
        Assert.StartsWith(IdentityTestSite.RedirectUri + "?", back.AbsoluteUri, StringComparison.Ordinal);
        var query = IdentityTestSite.Query(back);
        Assert.Equal("st-1", query["state"]);
        Assert.Equal(IdentityTestSite.Issuer, query["iss"]);

        var (status, body) = await site.ExchangeAsync(query["code"], verifier);
        Assert.Equal(HttpStatusCode.OK, status);
        Assert.Equal("Bearer", body.GetProperty("token_type").GetString());
        Assert.False(body.TryGetProperty("refresh_token", out _));

        var keys = await KeysAsync(site);
        var (idClaims, error) = WebJwtValidator.Validate(body.GetProperty("id_token").GetString(), keys, new WebJwtValidationParameters
        {
            Issuer = IdentityTestSite.Issuer, Audience = "app", Nonce = "n-1", Now = site.Clock.GetUtcNow()
        });
        Assert.Null(error);
        Assert.Equal("u1", idClaims!.Value.GetProperty("sub").GetString());
        Assert.Equal("ada@example.test", idClaims.Value.GetProperty("email").GetString());
        Assert.True(idClaims.Value.TryGetProperty("sid", out _));
        Assert.Equal(["pwd"], idClaims.Value.GetProperty("amr").EnumerateArray().Select(e => e.GetString()));

        var accessToken = body.GetProperty("access_token").GetString()!;
        var (accessClaims, accessError) = WebJwtValidator.Validate(accessToken, keys, new WebJwtValidationParameters
        {
            Issuer = IdentityTestSite.Issuer, Audience = IdentityTestSite.Issuer, Now = site.Clock.GetUtcNow(),
            AllowedTypes = [WebJwtValidationParameters.AccessTokenType], CheckAuthorizedParty = false
        });
        Assert.Null(accessError);
        Assert.Equal("app", accessClaims!.Value.GetProperty("client_id").GetString());

        // The token works on the site's own APIs and at userinfo.
        Assert.Equal("bearer|u1|openid profile email", await (await site.GetWithTokenAsync("/test/me", accessToken)).Content.ReadAsStringAsync());
        using var userinfo = JsonDocument.Parse(await (await site.GetWithTokenAsync("/connect/userinfo", accessToken)).Content.ReadAsStringAsync());
        Assert.Equal("ada", userinfo.RootElement.GetProperty("preferred_username").GetString());

        // Consent was remembered: the next authorization goes straight back to the app.
        var again = await browser.GetAsync(IdentityTestSite.AuthorizeUrl(IdentityTestSite.Pkce().Challenge));
        Assert.Equal(HttpStatusCode.Redirect, again.StatusCode);
        Assert.Contains("code=", again.Headers.Location!.Query, StringComparison.Ordinal);
    }

    [Fact]
    public async Task A_replayed_code_revokes_the_tokens_issued_with_it()
    {
        await using var site = await IdentityTestSite.StartAsync();
        var browser = await site.BrowserAsync();
        var (verifier, challenge) = IdentityTestSite.Pkce();
        var code = IdentityTestSite.Query(await IdentityTestSite.AuthorizeAsync(browser, IdentityTestSite.AuthorizeUrl(challenge)))["code"];

        var (status, body) = await site.ExchangeAsync(code, verifier);
        Assert.Equal(HttpStatusCode.OK, status);
        var token = body.GetProperty("access_token").GetString()!;
        Assert.Equal(HttpStatusCode.OK, (await site.GetWithTokenAsync("/test/me", token)).StatusCode);

        var (replayStatus, replay) = await site.ExchangeAsync(code, verifier);
        Assert.Equal(HttpStatusCode.BadRequest, replayStatus);
        Assert.Equal("invalid_grant", replay.GetProperty("error").GetString());
        Assert.Equal(HttpStatusCode.Unauthorized, (await site.GetWithTokenAsync("/test/me", token)).StatusCode);
    }

    [Fact]
    public async Task Bad_requests_are_refused_without_trusting_unregistered_redirects()
    {
        await using var site = await IdentityTestSite.StartAsync();
        var browser = await site.BrowserAsync();
        var (verifier, challenge) = IdentityTestSite.Pkce();

        // An unregistered redirect URI gets a page, never a redirect.
        var unregistered = await browser.GetAsync(IdentityTestSite.AuthorizeUrl(challenge, redirectUri: "https://evil.test/cb"));
        Assert.Equal(HttpStatusCode.BadRequest, unregistered.StatusCode);

        // Without PKCE the error goes back to the (registered) app.
        var noPkce = await browser.GetAsync("/connect/authorize?response_type=code&client_id=app&redirect_uri=" + Uri.EscapeDataString(IdentityTestSite.RedirectUri) + "&scope=openid&state=s");
        Assert.Equal(HttpStatusCode.Redirect, noPkce.StatusCode);
        Assert.Equal("invalid_request", IdentityTestSite.Query(noPkce.Headers.Location!)["error"]);

        var badScope = await browser.GetAsync(IdentityTestSite.AuthorizeUrl(challenge, "openid admin"));
        Assert.Equal("invalid_scope", IdentityTestSite.Query(badScope.Headers.Location!)["error"]);

        // A wrong verifier or a wrong secret does not get tokens.
        var code = IdentityTestSite.Query(await IdentityTestSite.AuthorizeAsync(browser, IdentityTestSite.AuthorizeUrl(challenge)))["code"];
        var (wrongSecret, secretError) = await site.ExchangeAsync(code, verifier, secret: "wrong-secret-wrong-secret-wrong-secret-x");
        Assert.Equal(HttpStatusCode.Unauthorized, wrongSecret);
        Assert.Equal("invalid_client", secretError.GetProperty("error").GetString());
        var (_, wrongVerifier) = await site.ExchangeAsync(code, IdentityTestSite.Pkce().Verifier);
        Assert.Equal("invalid_grant", wrongVerifier.GetProperty("error").GetString());

        // Denying consent tells the app.
        var denied = await IdentityTestSite.AuthorizeAsync(browser, IdentityTestSite.AuthorizeUrl(challenge, "openid orders:read"), approve: false);
        Assert.Equal("access_denied", IdentityTestSite.Query(denied)["error"]);
    }

    [Fact]
    public async Task Signed_out_users_are_sent_to_sign_in_and_come_back_to_the_request()
    {
        await using var site = await IdentityTestSite.StartAsync();
        var browser = await site.BrowserAsync(userId: null);
        var (_, challenge) = IdentityTestSite.Pkce();

        var none = await browser.GetAsync(IdentityTestSite.AuthorizeUrl(challenge, extra: "&prompt=none"));
        Assert.Equal("login_required", IdentityTestSite.Query(none.Headers.Location!)["error"]);

        var response = await browser.GetAsync(IdentityTestSite.AuthorizeUrl(challenge));
        Assert.Equal(HttpStatusCode.Redirect, response.StatusCode);
        var login = response.Headers.Location!.OriginalString;
        Assert.StartsWith("/login?returnUrl=", login, StringComparison.Ordinal);
        var returnUrl = Uri.UnescapeDataString(login["/login?returnUrl=".Length..]);
        Assert.StartsWith("/connect/authorize?pending=", returnUrl, StringComparison.Ordinal);

        Assert.Equal("signed in", await browser.GetStringAsync("/test/login/u1"));
        var back = await IdentityTestSite.AuthorizeAsync(browser, returnUrl);
        Assert.Equal("st-1", IdentityTestSite.Query(back)["state"]);
        Assert.True(IdentityTestSite.Query(back).ContainsKey("code"));
    }

    [Fact]
    public async Task A_request_waiting_for_a_fresh_sign_in_cannot_be_approved_directly() // security audit HIGH-09
    {
        await using var site = await IdentityTestSite.StartAsync();
        var browser = await site.BrowserAsync();
        var (_, challenge) = IdentityTestSite.Pkce();
        var consentPage = await browser.GetAsync(IdentityTestSite.AuthorizeUrl(challenge, "openid orders:read"));
        var csrf = IdentityTestSite.Field(await consentPage.Content.ReadAsStringAsync(), "__wl_csrf");

        site.Clock.Advance(TimeSpan.FromMinutes(1));
        // prompt=login sends the signed-in user to sign in again with a pending handle...
        var login = await browser.GetAsync(IdentityTestSite.AuthorizeUrl(challenge, "openid orders:read", extra: "&prompt=login"));
        Assert.Equal(HttpStatusCode.Redirect, login.StatusCode);
        var returnUrl = Uri.UnescapeDataString(login.Headers.Location!.OriginalString.Split("returnUrl=")[1]);
        var handle = Uri.UnescapeDataString(returnUrl.Split("pending=")[1]);

        // ...which must not be approved straight away without that sign-in.
        var approve = await browser.PostAsync("/connect/authorize/consent", new FormUrlEncodedContent(new Dictionary<string, string>
        {
            ["__wl_csrf"] = csrf, ["request"] = handle, ["decision"] = "allow"
        }));
        Assert.Equal(HttpStatusCode.Redirect, approve.StatusCode);
        Assert.StartsWith("/login?", approve.Headers.Location!.OriginalString, StringComparison.Ordinal);
        Assert.DoesNotContain("code=", approve.Headers.Location.OriginalString, StringComparison.Ordinal);
    }

    [Fact]
    public async Task One_approval_gives_one_code_even_when_sent_twice_at_once() // security audit MED-10
    {
        await using var site = await IdentityTestSite.StartAsync();
        var browser = await site.BrowserAsync();
        var (_, challenge) = IdentityTestSite.Pkce();
        var html = await (await browser.GetAsync(IdentityTestSite.AuthorizeUrl(challenge, "openid orders:read"))).Content.ReadAsStringAsync();
        var form = new Dictionary<string, string>
        {
            ["__wl_csrf"] = IdentityTestSite.Field(html, "__wl_csrf"), ["request"] = IdentityTestSite.Field(html, "request"), ["decision"] = "allow"
        };

        var responses = await Task.WhenAll(Enumerable.Range(0, 6).Select(_ => browser.PostAsync("/connect/authorize/consent", new FormUrlEncodedContent(form))));
        Assert.Single(responses, r => r.Headers.Location?.Query.Contains("code=", StringComparison.Ordinal) == true);
    }

    [Fact]
    public async Task Pushed_requests_are_single_use_and_required_when_the_client_says_so()
    {
        await using var site = await IdentityTestSite.StartAsync();
        var browser = await site.BrowserAsync();
        var (verifier, challenge) = IdentityTestSite.Pkce();
        const string redirect = "http://127.0.0.1:5005/cb";

        var direct = await browser.GetAsync(IdentityTestSite.AuthorizeUrl(challenge, "openid", "spa", redirect));
        Assert.Equal("invalid_request", IdentityTestSite.Query(direct.Headers.Location!)["error"]);

        var push = await site.Host.Client.PostAsync("/connect/par", new FormUrlEncodedContent(new Dictionary<string, string>
        {
            ["client_id"] = "spa", ["response_type"] = "code", ["redirect_uri"] = redirect, ["scope"] = "openid profile",
            ["state"] = "par-state", ["code_challenge"] = challenge, ["code_challenge_method"] = "S256"
        }));
        Assert.Equal(HttpStatusCode.Created, push.StatusCode);
        using var pushed = JsonDocument.Parse(await push.Content.ReadAsStringAsync());
        var requestUri = pushed.RootElement.GetProperty("request_uri").GetString()!;
        Assert.StartsWith(WebOidcEndpoints.RequestUriPrefix, requestUri, StringComparison.Ordinal);

        var url = "/connect/authorize?client_id=spa&request_uri=" + Uri.EscapeDataString(requestUri);
        var back = await IdentityTestSite.AuthorizeAsync(browser, url); // first-party client: no consent page
        Assert.Equal("par-state", IdentityTestSite.Query(back)["state"]);
        Assert.Equal(HttpStatusCode.BadRequest, (await browser.GetAsync(url)).StatusCode);

        // A public client redeems with PKCE alone.
        var (status, _) = await site.ExchangeAsync(IdentityTestSite.Query(back)["code"], verifier, "spa", secret: null, redirectUri: redirect);
        Assert.Equal(HttpStatusCode.OK, status);
    }

    [Fact]
    public async Task Refresh_tokens_rotate_a_quick_retry_gets_the_same_answer_and_later_reuse_revokes_the_grant()
    {
        await using var site = await IdentityTestSite.StartAsync();
        var browser = await site.BrowserAsync();
        var first = await site.SignInAppAsync(browser, "openid offline_access orders:read");
        var refresh = first.GetProperty("refresh_token").GetString()!;
        var form = new Dictionary<string, string> { ["grant_type"] = "refresh_token", ["refresh_token"] = refresh };

        var (status, second) = await site.TokenAsync(form);
        Assert.Equal(HttpStatusCode.OK, status);
        var rotated = second.GetProperty("refresh_token").GetString()!;
        Assert.NotEqual(refresh, rotated);

        // The client lost the answer and retries at once: same tokens back, nothing revoked.
        site.Clock.Advance(TimeSpan.FromSeconds(1));
        var (retryStatus, retry) = await site.TokenAsync(form);
        Assert.Equal(HttpStatusCode.OK, retryStatus);
        Assert.Equal(rotated, retry.GetProperty("refresh_token").GetString());
        Assert.Equal(second.GetProperty("access_token").GetString(), retry.GetProperty("access_token").GetString());

        // Narrowing works, widening does not.
        var narrowForm = new Dictionary<string, string> { ["grant_type"] = "refresh_token", ["refresh_token"] = rotated, ["scope"] = "openid admin" };
        Assert.Equal("invalid_scope", (await site.TokenAsync(narrowForm)).Body.GetProperty("error").GetString());

        // Later, the old token again: stolen. The whole family is revoked.
        site.Clock.Advance(TimeSpan.FromSeconds(10));
        var (reuseStatus, reuse) = await site.TokenAsync(form);
        Assert.Equal(HttpStatusCode.BadRequest, reuseStatus);
        Assert.Equal("invalid_grant", reuse.GetProperty("error").GetString());
        var (afterStatus, _) = await site.TokenAsync(new Dictionary<string, string> { ["grant_type"] = "refresh_token", ["refresh_token"] = rotated });
        Assert.Equal(HttpStatusCode.BadRequest, afterStatus);
        Assert.Equal(HttpStatusCode.Unauthorized, (await site.GetWithTokenAsync("/test/me", second.GetProperty("access_token").GetString()!)).StatusCode);
    }

    [Fact]
    public async Task A_refresh_retry_gives_nothing_once_the_account_is_disabled() // security audit LOW-07
    {
        await using var site = await IdentityTestSite.StartAsync();
        var first = await site.SignInAppAsync(await site.BrowserAsync(), "openid offline_access");
        var form = new Dictionary<string, string> { ["grant_type"] = "refresh_token", ["refresh_token"] = first.GetProperty("refresh_token").GetString()! };
        Assert.Equal(HttpStatusCode.OK, (await site.TokenAsync(form)).Status);

        // Disabled without a new security stamp (no event): the retry answer must not hand out its tokens.
        var users = site.Host.Services.GetRequiredService<CL.WebLogic.Auth.Users.IWebUserStore>();
        await users.UpdateAsync((await users.FindByIdAsync("u1", CancellationToken.None))! with { IsDisabled = true }, CancellationToken.None);
        site.Clock.Advance(TimeSpan.FromSeconds(1));
        var (status, retry) = await site.TokenAsync(form);
        Assert.Equal(HttpStatusCode.BadRequest, status);
        Assert.Equal("invalid_grant", retry.GetProperty("error").GetString());
    }

    [Fact]
    public async Task Client_credentials_with_a_sensitive_scope_get_an_opaque_token_that_can_be_introspected_and_revoked()
    {
        await using var site = await IdentityTestSite.StartAsync();
        var (status, body) = await site.TokenAsync(new Dictionary<string, string> { ["grant_type"] = "client_credentials", ["scope"] = "payments" }, "worker", IdentityTestSite.ApiSecret);
        Assert.Equal(HttpStatusCode.OK, status);
        var token = body.GetProperty("access_token").GetString()!;
        Assert.StartsWith("wlat_", token, StringComparison.Ordinal);
        Assert.Equal("bearer|client:worker|payments", await (await site.GetWithTokenAsync("/test/me", token)).Content.ReadAsStringAsync());

        var introspection = await site.PostClientAsync("/connect/introspect", new() { ["token"] = token }, "worker", IdentityTestSite.ApiSecret);
        using (var json = JsonDocument.Parse(await introspection.Content.ReadAsStringAsync()))
        {
            Assert.True(json.RootElement.GetProperty("active").GetBoolean());
            Assert.Equal("payments", json.RootElement.GetProperty("scope").GetString());
        }

        Assert.Equal(HttpStatusCode.OK, (await site.PostClientAsync("/connect/revoke", new() { ["token"] = token }, "worker", IdentityTestSite.ApiSecret)).StatusCode);
        Assert.Equal(HttpStatusCode.Unauthorized, (await site.GetWithTokenAsync("/test/me", token)).StatusCode);
        var after = await site.PostClientAsync("/connect/introspect", new() { ["token"] = token }, "worker", IdentityTestSite.ApiSecret);
        Assert.Contains("\"active\":false", await after.Content.ReadAsStringAsync(), StringComparison.Ordinal);

        // Client credentials cannot ask for user scopes.
        var (_, userScope) = await site.TokenAsync(new Dictionary<string, string> { ["grant_type"] = "client_credentials", ["scope"] = "openid" }, "worker", IdentityTestSite.ApiSecret);
        Assert.Equal("invalid_scope", userScope.GetProperty("error").GetString());
    }

    [Fact]
    public async Task A_changed_security_stamp_ends_the_users_tokens_and_notifies_the_app()
    {
        await using var site = await IdentityTestSite.StartAsync();
        var browser = await site.BrowserAsync();
        var tokens = await site.SignInAppAsync(browser, "openid offline_access");
        var access = tokens.GetProperty("access_token").GetString()!;
        Assert.Equal(HttpStatusCode.OK, (await site.GetWithTokenAsync("/test/me", access)).StatusCode);

        var users = site.Host.Services.GetRequiredService<CL.WebLogic.Auth.Users.IWebUserStore>();
        var user = (await users.FindByIdAsync("u1", CancellationToken.None))!;
        await users.UpdateAsync(user with { SecurityStamp = CL.WebLogic.Auth.Users.WebUser.NewStamp() }, CancellationToken.None);
        Assert.Equal(HttpStatusCode.Unauthorized, (await site.GetWithTokenAsync("/test/me", access)).StatusCode);
        var (_, refused) = await site.TokenAsync(new Dictionary<string, string> { ["grant_type"] = "refresh_token", ["refresh_token"] = tokens.GetProperty("refresh_token").GetString()! });
        Assert.Equal("invalid_grant", refused.GetProperty("error").GetString());

        // The event (published by the account services) revokes the grants and sends back-channel logout.
        var other = await site.SignInAppAsync(await site.BrowserAsync("u2"), "openid");
        site.Host.Context.Events.Publish(new CL.WebLogic.Auth.Events.SecurityStampChangedEvent("u2"));
        await WaitAsync(() => site.Sender.Messages.Count > 0);
        Assert.Equal("https://app.test/backchannel", site.Sender.Messages[0].Url.AbsoluteUri);
        var grants = await site.Host.Services.GetRequiredService<IWebOidcGrantStore>().FindGrantsByUserAsync("u2", CancellationToken.None);
        Assert.All(grants, g => Assert.NotNull(g.RevokedAt));
        Assert.Equal(HttpStatusCode.Unauthorized, (await site.GetWithTokenAsync("/test/me", other.GetProperty("access_token").GetString()!)).StatusCode);
    }

    [Fact]
    public async Task Revoking_a_grant_closes_realtime_connections_opened_with_its_tokens()
    {
        await using var site = await IdentityTestSite.StartAsync();
        var tokens = await site.SignInAppAsync(await site.BrowserAsync(), "openid offline_access");
        using var request = new HttpRequestMessage(HttpMethod.Get, "/_weblogic/realtime/sse");
        request.Headers.Authorization = new System.Net.Http.Headers.AuthenticationHeaderValue("Bearer", tokens.GetProperty("access_token").GetString());
        using var response = await site.Host.Client.SendAsync(request, HttpCompletionOption.ResponseHeadersRead);
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        var hub = site.Host.Services.GetRequiredService<CL.WebLogic.Realtime.Services.WebRealtimeHub>();
        await WaitAsync(() => hub.ConnectionCount == 1);

        var revoke = await site.PostClientAsync("/connect/revoke", new() { ["token"] = tokens.GetProperty("refresh_token").GetString()! });
        Assert.Equal(HttpStatusCode.OK, revoke.StatusCode);

        await using var stream = await response.Content.ReadAsStreamAsync();
        using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(5));
        var buffer = new byte[4096];
        while (await stream.ReadAsync(buffer, timeout.Token) > 0)
        {
            // Drain until the server closes the stream.
        }
        Assert.Equal(0, hub.ConnectionCount);
    }

    internal static async Task WaitAsync(Func<bool> condition)
    {
        for (var i = 0; i < 200 && !condition(); i++)
            await Task.Delay(10);
        Assert.True(condition());
    }
}
