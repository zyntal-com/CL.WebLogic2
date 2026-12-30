using CL.WebLogic.Auth.Accounts;
using CL.WebLogic.Auth.External;
using CL.WebLogic.Auth.Passkeys;
using CL.WebLogic.Auth.Users;
using CL.WebLogic.Configuration.Services;
using CL.WebLogic.Hosting.Services;
using CL.WebLogic.Testing.Services;
using CL.WebLogic.Runtime.Models;
using CodeLogic.Core.Results;
using Microsoft.Extensions.DependencyInjection;

namespace CL.WebLogic.IntegrationTests.Auth;

public sealed class ConnectedLoginTests
{
    private sealed class Provider(string name) : IWebExternalLoginProvider
    {
        public string Name => name;
        public string DisplayName => name.ToUpperInvariant();
        public ValueTask<string> GetChallengeUrlAsync(WebExternalChallenge challenge, CancellationToken cancellationToken) => ValueTask.FromResult("https://idp.test/");
        public ValueTask<Result<WebExternalLoginInfo>> HandleCallbackAsync(WebRequestContext request, WebExternalChallenge challenge, CancellationToken cancellationToken) =>
            throw new NotSupportedException();
    }

    private static Task<WebLogicTestHost> StartAsync() => AuthTestSite.StartAsync(web: web =>
    {
        web.Services.AddSingleton<IWebExternalLoginProvider>(new Provider("alpha"));
        web.Services.AddSingleton<IWebExternalLoginProvider>(new Provider("beta"));
    });

    private static async Task<WebUser> CreateAsync(WebLogicTestHost host, string id, params string[] providers)
    {
        var users = (InMemoryWebUserStore)host.Services.GetRequiredService<IWebUserStore>();
        var user = new WebUser { Id = id, UserName = id };
        await users.CreateAsync(user, default);
        foreach (var provider in providers)
            await users.AddExternalLoginAsync(id, provider, id + "-" + provider, default);
        return user;
    }

    [Fact]
    public async Task The_last_way_to_sign_in_is_not_removed()
    {
        await using var host = await StartAsync();
        var logins = host.Services.GetRequiredService<WebExternalLogins>();
        var user = await CreateAsync(host, "u1", "alpha", "beta", "gone");
        await CreateAsync(host, "u2", "alpha");

        var listed = await logins.ListAsync(user, default);
        Assert.Equal(["alpha", "beta", "gone"], listed.Select(l => l.Provider));
        Assert.Equal("ALPHA", listed[0].DisplayName);
        Assert.All(listed, l => Assert.True(l.CanRemove));

        Assert.True((await logins.RemoveAsync(user, "alpha", allowLast: false, default)).IsSuccess);
        // "gone" is a provider the site no longer has: it is no way in, so beta is the last one.
        var refused = await logins.RemoveAsync(user, "beta", allowLast: false, default);
        Assert.Equal(WebAuthErrorCodes.LastSignInMethod, refused.Error!.Code);
        Assert.True((await logins.RemoveAsync(user, "beta", allowLast: true, default)).IsSuccess);
        Assert.Equal(WebAuthErrorCodes.ExternalLoginNotFound, (await logins.RemoveAsync(user, "beta", allowLast: true, default)).Error!.Code);
    }

    // Holds the first two readers until both are here, so that two removals both see the other link.
    private sealed class MeetingPasskeys : IWebPasskeyStore
    {
        private readonly TaskCompletionSource _both = new(TaskCreationOptions.RunContinuationsAsynchronously);
        private int _arrived;

        public async Task<IReadOnlyList<WebPasskey>> ListAsync(string userId, CancellationToken cancellationToken)
        {
            if (Interlocked.Increment(ref _arrived) == 2)
                _both.SetResult();
            await _both.Task.WaitAsync(TimeSpan.FromSeconds(10), cancellationToken);
            return [];
        }

        public Task<WebPasskey?> FindAsync(string credentialId, CancellationToken cancellationToken) => throw new NotSupportedException();
        public Task<bool> AddAsync(WebPasskey passkey, CancellationToken cancellationToken) => throw new NotSupportedException();
        public Task<bool> TryRecordUseAsync(string credentialId, long expectedSignCount, long signCount, bool backedUp, DateTimeOffset usedAt, CancellationToken cancellationToken) => throw new NotSupportedException();
        public Task<bool> RenameAsync(string userId, string credentialId, string name, CancellationToken cancellationToken) => throw new NotSupportedException();
        public Task<bool> DeleteAsync(string userId, string credentialId, CancellationToken cancellationToken) => throw new NotSupportedException();
    }

    [Fact]
    public async Task Two_removals_at_once_leave_a_way_in()
    {
        await using var host = await StartAsync();
        var user = await CreateAsync(host, "u1", "alpha", "beta");
        var users = host.Services.GetRequiredService<IWebUserStore>();
        var logins = new WebExternalLogins(users, new MeetingPasskeys(), host.Services.GetRequiredService<WebExternalLoginFlow>(),
            host.Services.GetRequiredService<WebLogicConfigHolder>());

        var results = await Task.WhenAll(
            Task.Run(() => logins.RemoveAsync(user, "alpha", allowLast: false, default)),
            Task.Run(() => logins.RemoveAsync(user, "beta", allowLast: false, default)));

        Assert.Contains(results, r => r.Error?.Code == WebAuthErrorCodes.LastSignInMethod);
        Assert.NotEmpty(await ((IWebUserExternalLoginStore)users).ListExternalLoginsAsync("u1", default));
    }

    [Fact]
    public async Task Removing_a_login_changes_the_security_stamp()
    {
        await using var host = await StartAsync();
        var logins = host.Services.GetRequiredService<WebExternalLogins>();
        var users = host.Services.GetRequiredService<IWebUserStore>();
        var user = await CreateAsync(host, "u1", "alpha", "beta");

        Assert.True((await logins.RemoveAsync(user, "alpha", allowLast: false, default)).IsSuccess);

        Assert.NotEqual(user.SecurityStamp, (await users.FindByIdAsync("u1", default))!.SecurityStamp);
    }

    [Fact]
    public async Task A_password_or_a_passkey_lets_the_only_link_go()
    {
        await using var host = await StartAsync();
        var logins = host.Services.GetRequiredService<WebExternalLogins>();
        var withPassword = await CreateAsync(host, "p", "alpha") with { PasswordHash = "hash" };
        Assert.True(Assert.Single(await logins.ListAsync(withPassword, default)).CanRemove);

        var withPasskey = await CreateAsync(host, "k", "alpha");
        Assert.False(Assert.Single(await logins.ListAsync(withPasskey, default)).CanRemove);
        await host.Services.GetRequiredService<IWebPasskeyStore>().AddAsync(new WebPasskey
        {
            CredentialId = "c1", UserId = "k", UserHandle = "h", Name = "Key", PublicKey = [1], SignCount = 0, CreatedAt = DateTimeOffset.UtcNow
        }, default);
        Assert.True(Assert.Single(await logins.ListAsync(withPasskey, default)).CanRemove);
    }
}
