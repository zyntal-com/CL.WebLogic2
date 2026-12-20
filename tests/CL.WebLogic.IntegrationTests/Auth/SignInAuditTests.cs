using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using CL.WebLogic.Auth.Accounts;
using CL.WebLogic.Auth.Handlers;
using CL.WebLogic.Auth.Notifications;
using CL.WebLogic.Auth.Users;
using CL.WebLogic.Hosting.Services;
using CL.WebLogic.Security.Jose;
using CL.WebLogic.Security.Pipeline;
using CL.WebLogic.Security.Tenancy;
using CL.WebLogic.Testing.Services;
using Microsoft.Extensions.DependencyInjection;

namespace CL.WebLogic.IntegrationTests.Auth;

/// <summary>Regression tests from the 5.1 security audit: lockout, tenants, the second factor and bearer sign-in times.</summary>
public sealed class SignInAuditTests
{
    [Fact]
    public async Task Regression_wrong_passwords_do_not_lock_out_an_account_without_one()
    {
        // Security audit L1: guesses against a password-less account locked its magic links out.
        await using var host = await AuthTestSite.StartAsync(c => c.Auth.Lockout.MaxFailedAttempts = 2);
        var user = await AuthTestSite.CreateUserAsync(host, change: u => u with { PasswordHash = null });
        for (var i = 0; i < 4; i++)
            Assert.Equal("InvalidCredentials", await AuthTestSite.LoginAsync(host.Client, password: "guess " + i));

        var stored = (await host.Services.GetRequiredService<IWebUserStore>().FindByIdAsync(user.Id, default))!;
        Assert.Equal((0, null), (stored.FailedAccessCount, stored.LockoutEnd));
        await host.Services.GetRequiredService<WebAccountService>().RequestMagicLinkAsync(user.Email!, default);
        var token = AuthTestSite.TokenFrom(await AuthTestSite.WaitForMailAsync(host, WebSecurityNotificationKind.MagicLink));
        Assert.Equal("Succeeded", await AuthTestSite.PostAsync(host.Client, "/auth/magic", new { token }));
    }

    [Fact]
    public async Task Regression_reauthentication_checks_the_signed_in_user_not_a_namesake()
    {
        // Security audit L3: the password was checked against whichever user the name found first.
        await using var host = await AuthTestSite.StartAsync(web: w => w.UseHostTenants(new Dictionary<string, string> { ["127.0.0.1"] = "acme" }));
        var tenants = await AuthTestSite.CreateUserAsync(host, "sam", u => u with { TenantId = "acme" }, "sam@acme.test");
        var global = await AuthTestSite.CreateUserAsync(host, "sam", email: "sam@global.test");
        await host.Services.GetRequiredService<WebAccountService>().RequestMagicLinkAsync(global.Email!, default);
        var token = AuthTestSite.TokenFrom(await AuthTestSite.WaitForMailAsync(host, WebSecurityNotificationKind.MagicLink, global.Email));
        Assert.Equal("Succeeded", await AuthTestSite.PostAsync(host.Client, "/auth/magic", new { token }));

        var users = host.Services.GetRequiredService<IWebUserStore>();
        Assert.Equal("InvalidCredentials", await AuthTestSite.PostAsync(host.Client, "/auth/reauth", new { password = "wrong password!" }));
        Assert.Equal(0, (await users.FindByIdAsync(tenants.Id, default))!.FailedAccessCount); // the namesake is not charged
        Assert.Equal(1, (await users.FindByIdAsync(global.Id, default))!.FailedAccessCount);

        Assert.Equal("Succeeded", await AuthTestSite.PostAsync(host.Client, "/auth/reauth", new { password = AuthTestSite.Password }));
        var me = (await AuthTestSite.MeAsync(host.Client))!.Value;
        Assert.Equal(global.Id, me.GetProperty("user").GetString());
        Assert.Equal("pwd", me.GetProperty("methods").GetString()); // re-authenticated, not just "link"
    }

    [Fact]
    public async Task Reauthentication_that_proves_another_account_reports_a_failure()
    {
        // A validator that finds users by name may prove someone else: that is no success status.
        await using var host = await AuthTestSite.StartAsync(web: w => w.UseCredentialValidator<OtherUserValidator>());
        await AuthTestSite.CreateUserAsync(host);
        Assert.Equal("Succeeded", await AuthTestSite.PostAsync(host.Client, "/auth/external", new { login = "alice" }));

        Assert.Equal("InvalidCredentials", await AuthTestSite.PostAsync(host.Client, "/auth/reauth", new { password = AuthTestSite.Password }));
        Assert.Equal("ext:steam", (await AuthTestSite.MeAsync(host.Client))!.Value.GetProperty("methods").GetString());
    }

    [Fact]
    public async Task Regression_a_pending_second_factor_completes_only_on_its_own_tenant()
    {
        // Security audit MED-08: the second factor did not check the request's tenant.
        await using var host = await AuthTestSite.StartAsync(web: w => w.UseTenantResolver<HeaderTenantResolver>());
        var user = await AuthTestSite.CreateUserAsync(host, change: u => u with { TenantId = "acme" });
        var secret = await AuthTestSite.EnableTwoFactorAsync(host, user);
        host.Client.DefaultRequestHeaders.Add("X-Tenant", "acme");
        Assert.Equal("RequiresTwoFactor", await AuthTestSite.LoginAsync(host.Client));

        host.Client.DefaultRequestHeaders.Remove("X-Tenant");
        host.Client.DefaultRequestHeaders.Add("X-Tenant", "globex");
        Assert.Equal("InvalidCredentials", await AuthTestSite.PostAsync(host.Client, "/auth/2fa", new { code = AuthTestSite.NextCode(secret) }));
        Assert.Null(await AuthTestSite.MeAsync(host.Client));
    }

    [Fact]
    public async Task Regression_a_passkey_counts_as_the_second_factor_after_a_required_password_change()
    {
        // Security audit L4: after a passkey sign-in and a forced password change, TOTP was asked again.
        await using var host = await PasskeyTestSite.StartAsync();
        using var authenticator = await PasskeyTestSite.EnrolAsync(host);
        var users = host.Services.GetRequiredService<IWebUserStore>();
        var alice = (await users.FindByLoginAsync("alice", default))!;
        await AuthTestSite.EnableTwoFactorAsync(host, alice);
        alice = (await users.FindByIdAsync(alice.Id, default))!;
        await users.UpdateAsync(alice with { RequiresPasswordChange = true }, default);

        var (options, state) = await PasskeyTestSite.BeginAsync(host.Client, "signin");
        var response = await AuthTestSite.PostRawAsync(host.Client, "/pk/signin/finish", new { credential = authenticator.Get(options), state });
        var json = await response.Content.ReadFromJsonAsync<JsonElement>();
        Assert.Equal("RequiresPasswordChange", json.GetProperty("status").GetString());

        var completed = await AuthTestSite.PostAsync(host.Client, "/auth/complete-change", new { token = json.GetProperty("token").GetString(), newPassword = "a fresh passphrase" });
        Assert.Equal("Succeeded", completed);
        Assert.Equal("passkey", (await AuthTestSite.MeAsync(host.Client))!.Value.GetProperty("methods").GetString());
    }

    [Fact]
    public async Task Regression_bearer_identities_keep_the_auth_time_of_the_token()
    {
        // Security audit (info): the bearer handler dropped AuthenticatedAt, so RequireRecentSignIn always failed.
        using var issuer = new WebTestTokenIssuer();
        const string audience = "https://api.site.test";
        await using var host = await AuthTestSite.StartAsync(web: w => w.AddJwtBearer(new WebJwtBearerOptions { Authority = issuer.Issuer, Audience = audience }),
            options: new WebLogicTestHostOptions
            {
                ConfigureServices = services => services.AddHttpClient(WebOidcMetadata.HttpClientName)
                    .ConfigurePrimaryHttpMessageHandler(() => issuer).SetHandlerLifetime(Timeout.InfiniteTimeSpan)
            });
        var authTime = DateTimeOffset.UtcNow.AddMinutes(-2).ToUnixTimeSeconds();
        using var request = new HttpRequestMessage(HttpMethod.Get, "/me");
        request.Headers.TryAddWithoutValidation("Authorization", "Bearer " + issuer.CreateToken("user-7", audience, new { auth_time = authTime }));

        var response = await host.Client.SendAsync(request);
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        Assert.Equal(authTime, (await response.Content.ReadFromJsonAsync<JsonElement>()).GetProperty("authenticatedAt").GetInt64());
    }

    private sealed class OtherUserValidator : CL.WebLogic.Auth.SignIn.IWebCredentialValidator
    {
        public Task<CL.WebLogic.Auth.SignIn.WebSignInResult> ValidateAsync(string login, string password, WebSecurityContext security, CancellationToken cancellationToken) =>
            Task.FromResult(CL.WebLogic.Auth.SignIn.WebSignInResult.Of(CL.WebLogic.Auth.SignIn.WebSignInStatus.Succeeded, new WebUser { Id = "someone-else", UserName = login }));
    }

    private sealed class HeaderTenantResolver : IWebTenantResolver
    {
        public ValueTask<string?> ResolveAsync(WebSecurityContext context, CancellationToken cancellationToken) =>
            ValueTask.FromResult<string?>(context.HttpContext.Request.Headers["X-Tenant"].ToString() is { Length: > 0 } tenant ? tenant : null);
    }
}
