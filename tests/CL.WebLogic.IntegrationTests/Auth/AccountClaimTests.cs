using CL.WebLogic.Auth.Accounts;
using CL.WebLogic.Auth.ApiKeys;
using CL.WebLogic.Auth.Events;
using CL.WebLogic.Auth.Notifications;
using CL.WebLogic.Auth.Passkeys;
using CL.WebLogic.Auth.TwoFactor;
using CL.WebLogic.Auth.Users;
using CL.WebLogic.Testing.Services;
using Microsoft.Extensions.DependencyInjection;

namespace CL.WebLogic.IntegrationTests.Auth;

/// <summary>
/// Security audit H1: someone registers another person's address and sets up credentials. When the
/// owner proves the address (magic link, password reset), every one of those credentials goes.
/// </summary>
public sealed class AccountClaimTests
{
    private const string Victim = "victim@example.test";

    [Fact]
    public async Task Regression_a_magic_link_on_an_unconfirmed_account_removes_the_squatters_credentials()
    {
        // Without RequireConfirmedEmail the squatter signs in with the password they set (apps that
        // sign new users in straight after registration behave the same).
        await using var host = await AuthTestSite.StartAsync(c => c.Auth.RequireConfirmedEmail = false);
        var squatter = host.CreateClient();
        var (user, apiKey) = await SquatAsync(host, squatter);

        await host.Services.GetRequiredService<WebAccountService>().RequestMagicLinkAsync(Victim, default);
        var token = AuthTestSite.TokenFrom(await AuthTestSite.WaitForMailAsync(host, WebSecurityNotificationKind.MagicLink));
        Assert.Equal("Succeeded", await AuthTestSite.PostAsync(host.Client, "/auth/magic", new { token }));

        var claimed = await AssertSquatterGoneAsync(host, squatter, user, apiKey);
        Assert.Null(claimed.PasswordHash);
        Assert.NotNull(await AuthTestSite.MeAsync(host.Client));
    }

    [Fact]
    public async Task Claiming_an_unconfirmed_account_publishes_AccountClaimedEvent_once_after_the_stamp_change()
    {
        await using var host = await AuthTestSite.StartAsync(c => c.Auth.RequireConfirmedEmail = false);
        var (user, _) = await SquatAsync(host, host.CreateClient());
        var events = new List<object>();
        host.Context.Events.Subscribe<SecurityStampChangedEvent>(e => { lock (events) events.Add(e); });
        host.Context.Events.Subscribe<AccountClaimedEvent>(e => { lock (events) events.Add(e); });
        var accounts = host.Services.GetRequiredService<WebAccountService>();

        await accounts.RequestMagicLinkAsync(Victim, default);
        var token = AuthTestSite.TokenFrom(await AuthTestSite.WaitForMailAsync(host, WebSecurityNotificationKind.MagicLink));
        Assert.Equal("Succeeded", await AuthTestSite.PostAsync(host.Client, "/auth/magic", new { token }));

        Assert.Equal(new AccountClaimedEvent(user.Id), Assert.Single(events.OfType<AccountClaimedEvent>()));
        Assert.IsType<SecurityStampChangedEvent>(events[events.FindIndex(e => e is AccountClaimedEvent) - 1]);
    }

    [Fact]
    public async Task Regression_a_password_reset_on_an_unconfirmed_account_removes_the_squatters_credentials()
    {
        // Without RequireConfirmedEmail the squatter signs in with the password they set (apps that
        // sign new users in straight after registration behave the same).
        await using var host = await AuthTestSite.StartAsync(c => c.Auth.RequireConfirmedEmail = false);
        var squatter = host.CreateClient();
        var (user, apiKey) = await SquatAsync(host, squatter);
        var accounts = host.Services.GetRequiredService<WebAccountService>();

        await accounts.RequestPasswordResetAsync(Victim, default);
        var token = AuthTestSite.TokenFrom(await AuthTestSite.WaitForMailAsync(host, WebSecurityNotificationKind.PasswordReset));
        Assert.True((await accounts.ResetPasswordAsync(token, "the owner's own passphrase", default)).IsSuccess);

        var claimed = await AssertSquatterGoneAsync(host, squatter, user, apiKey);
        Assert.NotNull(claimed.PasswordHash);
        Assert.Equal("Succeeded", await AuthTestSite.LoginAsync(host.Client, "squat", "the owner's own passphrase"));
    }

    [Fact]
    public async Task A_password_reset_on_a_confirmed_account_keeps_its_other_credentials()
    {
        await using var host = await AuthTestSite.StartAsync();
        var user = await AuthTestSite.CreateUserAsync(host);
        await AuthTestSite.EnableTwoFactorAsync(host, user);
        var accounts = host.Services.GetRequiredService<WebAccountService>();

        await accounts.RequestPasswordResetAsync(user.Email!, default);
        var token = AuthTestSite.TokenFrom(await AuthTestSite.WaitForMailAsync(host, WebSecurityNotificationKind.PasswordReset));
        Assert.True((await accounts.ResetPasswordAsync(token, "a brand new passphrase", default)).IsSuccess);

        Assert.True((await host.Services.GetRequiredService<IWebUserStore>().FindByIdAsync(user.Id, default))!.TwoFactorEnabled);
    }

    [Fact]
    public async Task Regression_passkey_sign_in_respects_RequireConfirmedEmail()
    {
        await using var host = await PasskeyTestSite.StartAsync(c => c.Auth.RequireConfirmedEmail = true);
        using var authenticator = await PasskeyTestSite.EnrolAsync(host);
        var users = host.Services.GetRequiredService<IWebUserStore>();
        var alice = (await users.FindByLoginAsync("alice", default))!;
        await users.UpdateAsync(alice with { EmailConfirmed = false }, default);

        Assert.Equal("NotAllowed", await PasskeyTestSite.AssertAsync(host.Client, authenticator));
        Assert.Null(await AuthTestSite.MeAsync(host.Client));

        await users.UpdateAsync(alice with { EmailConfirmed = true }, default);
        Assert.Equal("Succeeded", await PasskeyTestSite.AssertAsync(host.Client, authenticator));
    }

    /// <summary>Registers <see cref="Victim"/> unconfirmed and gives it every credential a squatter could add.</summary>
    private static async Task<(WebUser User, WebApiKey ApiKey)> SquatAsync(WebLogicTestHost host, HttpClient squatter)
    {
        var services = host.Services;
        var registered = await services.GetRequiredService<WebAccountService>().RegisterAsync(
            new WebRegistration { UserName = "squat", Email = Victim, Password = AuthTestSite.Password, SendVerificationEmail = false }, default);
        Assert.True(registered.IsSuccess, registered.Error?.Message);
        var user = registered.Value!;
        Assert.Equal("Succeeded", await AuthTestSite.LoginAsync(squatter, "squat"));

        await AuthTestSite.EnableTwoFactorAsync(host, user);
        user = (await services.GetRequiredService<IWebUserStore>().FindByIdAsync(user.Id, default))!;
        Assert.True(await services.GetRequiredService<IWebPasskeyStore>().AddAsync(new WebPasskey
        {
            CredentialId = "squatter-key",
            UserId = user.Id,
            UserHandle = user.Id,
            PublicKey = [1, 2, 3]
        }, default));
        await ((IWebUserExternalLoginStore)services.GetRequiredService<IWebUserStore>()).AddExternalLoginAsync(user.Id, "steam", "squatter-steam-id", default);
        var apiKey = await services.GetRequiredService<WebApiKeyService>().CreateAsync(new WebApiKeyRequest { Name = "squatter", UserId = user.Id }, default);
        Assert.True(await services.GetRequiredService<IWebRecoveryCodeStore>().CountAsync(user.Id, default) > 0);
        return (user, apiKey.Key);
    }

    private static async Task<WebUser> AssertSquatterGoneAsync(WebLogicTestHost host, HttpClient squatter, WebUser before, WebApiKey apiKey)
    {
        var services = host.Services;
        var claimed = (await services.GetRequiredService<IWebUserStore>().FindByIdAsync(before.Id, default))!;
        Assert.True(claimed.EmailConfirmed);
        Assert.False(claimed.TwoFactorEnabled);
        Assert.NotEqual(before.SecurityStamp, claimed.SecurityStamp);
        Assert.Empty(await services.GetRequiredService<IWebPasskeyStore>().ListAsync(before.Id, default));
        Assert.Equal(0, await services.GetRequiredService<IWebRecoveryCodeStore>().CountAsync(before.Id, default));
        Assert.Null(await ((IWebUserExternalLoginStore)services.GetRequiredService<IWebUserStore>()).FindByExternalLoginAsync("steam", "squatter-steam-id", default));
        Assert.NotNull((await services.GetRequiredService<IWebApiKeyStore>().FindByIdAsync(apiKey.Id, default))!.RevokedAt);
        Assert.Null(await AuthTestSite.MeAsync(squatter));
        Assert.NotEqual("Succeeded", await AuthTestSite.LoginAsync(squatter, "squat"));
        return claimed;
    }
}
