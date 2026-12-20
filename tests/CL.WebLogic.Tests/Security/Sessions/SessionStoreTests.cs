using System.Net;
using CL.WebLogic.Auth.Users;
using CL.WebLogic.Security.Sessions;

namespace CL.WebLogic.Tests.Security.Sessions;

/// <summary>The in-memory stores' update rules and the session's client-address binding.</summary>
public sealed class SessionStoreTests
{
    private static WebSessionRecord Session(string idHash) => new()
    {
        IdHash = idHash, CreatedAt = DateTimeOffset.UtcNow, LastSeenAt = DateTimeOffset.UtcNow,
        AbsoluteExpiresAt = DateTimeOffset.UtcNow.AddHours(1), ExpiresAt = DateTimeOffset.UtcNow.AddHours(1), CsrfSecret = "s", UserId = "u1"
    };

    [Fact]
    public async Task Updating_a_session_never_recreates_a_deleted_one() // security audit H3
    {
        var store = new InMemoryWebSessionStore();
        Assert.False(await store.UpdateAsync(Session("a"), default));
        Assert.Equal(0, store.Count);

        await store.SaveAsync(Session("a"), default);
        Assert.True(await store.UpdateAsync(Session("a") with { UserAgent = "Firefox" }, default));
        Assert.Equal("Firefox", (await store.GetAsync("a", default))!.UserAgent);

        await store.DeleteForUserAsync("u1", default);
        Assert.False(await store.UpdateAsync(Session("a"), default));
        Assert.Equal(0, store.Count);
    }

    [Fact]
    public async Task The_default_update_of_older_stores_does_not_recreate_either()
    {
        IWebSessionStore store = new SaveOnlyStore();
        Assert.False(await store.UpdateAsync(Session("a"), default));
        Assert.Null(await store.GetAsync("a", default));
        await store.SaveAsync(Session("a"), default);
        Assert.True(await store.UpdateAsync(Session("a"), default));
    }

    [Fact]
    public async Task Updating_a_user_from_a_stale_copy_keeps_the_lockout_state() // security audit MED-21
    {
        var store = new InMemoryWebUserStore();
        var user = new WebUser { Id = "u1", UserName = "alice" };
        await store.CreateAsync(user, default);
        await store.RecordFailedAccessAsync(user.Id, 1, DateTimeOffset.UtcNow.AddMinutes(5), default);

        await store.UpdateAsync(user with { PasswordHash = "rehashed" }, default);

        var current = (await store.FindByIdAsync(user.Id, default))!;
        Assert.Equal("rehashed", current.PasswordHash);
        Assert.NotNull(current.LockoutEnd);
    }

    [Fact]
    public async Task All_external_logins_of_a_user_can_be_removed()
    {
        var store = new InMemoryWebUserStore();
        await store.CreateAsync(new WebUser { Id = "u1", UserName = "alice" }, default);
        await store.CreateAsync(new WebUser { Id = "u2", UserName = "bob" }, default);
        await store.AddExternalLoginAsync("u1", "steam", "1", default);
        await store.AddExternalLoginAsync("u1", "github", "2", default);
        await store.AddExternalLoginAsync("u2", "steam", "3", default);

        Assert.Equal(2, await store.RemoveExternalLoginsAsync("u1", default));
        Assert.Null(await store.FindByExternalLoginAsync("steam", "1", default));
        Assert.Equal("u2", (await store.FindByExternalLoginAsync("steam", "3", default))?.Id);
    }

    [Fact]
    public void The_client_ip_binding_is_keyed_by_the_session_token() // security audit L7
    {
        var token = WebSessionTokens.NewToken();
        var ip = IPAddress.Parse("203.0.113.7");
        Assert.Equal(WebSessionTokens.ClientIpHash(token, ip), WebSessionTokens.ClientIpHash(token, ip));
        Assert.NotEqual(WebSessionTokens.ClientIpHash(token, ip), WebSessionTokens.ClientIpHash(token, IPAddress.Parse("203.0.113.8")));
        Assert.NotEqual(WebSessionTokens.ClientIpHash(token, ip), WebSessionTokens.ClientIpHash(WebSessionTokens.NewToken(), ip));
        Assert.Null(WebSessionTokens.ClientIpHash(token, null));
    }

    /// <summary>A store written before <see cref="IWebSessionStore.UpdateAsync"/> existed.</summary>
    private sealed class SaveOnlyStore : IWebSessionStore
    {
        private readonly Dictionary<string, WebSessionRecord> _rows = [];

        public Task<WebSessionRecord?> GetAsync(string idHash, CancellationToken cancellationToken) => Task.FromResult(_rows.GetValueOrDefault(idHash));

        public Task SaveAsync(WebSessionRecord record, CancellationToken cancellationToken)
        {
            _rows[record.IdHash] = record;
            return Task.CompletedTask;
        }

        public Task DeleteAsync(string idHash, CancellationToken cancellationToken)
        {
            _rows.Remove(idHash);
            return Task.CompletedTask;
        }

        public Task<int> DeleteForUserAsync(string userId, CancellationToken cancellationToken) => Task.FromResult(0);

        public Task<int> DeleteExpiredAsync(DateTimeOffset now, CancellationToken cancellationToken) => Task.FromResult(0);
    }
}
