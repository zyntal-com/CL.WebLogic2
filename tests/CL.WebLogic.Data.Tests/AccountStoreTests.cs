using CL.WebLogic.Auth.ApiKeys;
using CL.WebLogic.Auth.Users;
using CL.WebLogic.Data.Stores;
using CL.WebLogic.Security.Sessions;

namespace CL.WebLogic.Data.Tests;

/// <summary>Users, external logins, sessions and API keys.</summary>
[Collection(DataTestGroup.Name)]
public sealed class AccountStoreTests(DataFixture fixture)
{
    private static string Id() => Guid.NewGuid().ToString("N")[..12];

    private static WebUser User(string name) => new() { Id = Id(), UserName = name, Email = name + "@Example.test" };

    [Theory, MemberData(nameof(DataFixture.Providers), MemberType = typeof(DataFixture))]
    public async Task Users_are_unique_by_name_and_email_regardless_of_case_and_found_by_either(string provider)
    {
        var store = new DataWebUserStore(fixture.Db(provider));
        var name = "Alice" + Id();
        var alice = User(name) with { SuspendedUntil = DateTimeOffset.MaxValue, SuspensionReason = "test", Groups = ["a", "b"] };

        Assert.True((await store.CreateAsync(alice, default)).IsSuccess);
        Assert.False((await store.CreateAsync(User(name.ToUpperInvariant()), default)).IsSuccess);
        Assert.False((await store.CreateAsync(User("other" + Id()) with { Email = alice.Email!.ToLowerInvariant() }, default)).IsSuccess);

        var byName = await store.FindByLoginAsync(name.ToLowerInvariant(), default);
        Assert.Equal(alice.Id, byName?.Id);
        Assert.Equal(DateTimeOffset.MaxValue, byName?.SuspendedUntil);
        Assert.Equal(["a", "b"], byName!.Groups);
        Assert.Equal(alice.Id, (await store.FindByLoginAsync(alice.Email!.ToUpperInvariant(), default))?.Id);
        Assert.Equal(alice.Id, (await store.FindByEmailAsync(alice.Email, default))?.Id);
        Assert.Null(await store.FindByLoginAsync("nobody" + Id(), default));

        await store.UpdateAsync(byName with { IsDisabled = true }, default);
        Assert.True((await store.FindByIdAsync(alice.Id, default))!.IsDisabled);
    }

    [Theory, MemberData(nameof(DataFixture.Providers), MemberType = typeof(DataFixture))]
    public async Task Listing_users_is_limited_to_one_tenant_and_can_be_searched(string provider)
    {
        var store = new DataWebUserStore(fixture.Db(provider));
        var tenant = "list" + Id();
        var other = "other" + Id();
        var mine = User("zoe" + Id()) with { TenantId = tenant };
        var also = User("adam" + Id()) with { TenantId = tenant };
        Assert.True((await store.CreateAsync(mine, default)).IsSuccess);
        Assert.True((await store.CreateAsync(also, default)).IsSuccess);
        Assert.True((await store.CreateAsync(User("eve" + Id()) with { TenantId = other }, default)).IsSuccess);

        var all = await store.ListAsync(tenant, null, 0, 50, default);
        Assert.Equal([also.Id, mine.Id], all.Select(u => u.Id));
        Assert.Equal([mine.Id], (await store.ListAsync(tenant, "zoe", 0, 50, default)).Select(u => u.Id));
        Assert.Single(await store.ListAsync(tenant, null, 1, 50, default));
    }

    [Theory, MemberData(nameof(DataFixture.Providers), MemberType = typeof(DataFixture))]
    public async Task Users_are_unique_per_tenant_so_one_person_can_exist_in_two_tenants(string provider)
    {
        var store = new DataWebUserStore(fixture.Db(provider));
        var name = "anna" + Id();
        var acme = "acme" + Id();
        var globex = "globex" + Id();

        var inAcme = User(name) with { TenantId = acme };
        var inGlobex = User(name) with { TenantId = globex };
        Assert.True((await store.CreateAsync(inAcme, default)).IsSuccess);
        Assert.True((await store.CreateAsync(inGlobex, default)).IsSuccess);
        Assert.False((await store.CreateAsync(User(name) with { TenantId = acme }, default)).IsSuccess);
        Assert.False((await store.CreateAsync(User("x" + Id()) with { TenantId = globex, Email = inGlobex.Email!.ToLowerInvariant() }, default)).IsSuccess);

        Assert.Equal(inAcme.Id, (await store.FindByLoginAsync(acme, name, default))?.Id);
        Assert.Equal(inGlobex.Id, (await store.FindByLoginAsync(globex, inGlobex.Email!, default))?.Id);
        Assert.Equal(inGlobex.Id, (await store.FindByEmailAsync(globex, inGlobex.Email!, default))?.Id);
        Assert.Null(await store.FindByLoginAsync("other" + Id(), name, default));
        Assert.Null(await store.FindByLoginAsync((string?)null, name, default));

        var global = User(name) with { Email = null };
        Assert.True((await store.CreateAsync(global, default)).IsSuccess);
        Assert.Equal(global.Id, (await store.FindByLoginAsync((string?)null, name, default))?.Id);
        Assert.Equal(inAcme.Id, (await store.FindByLoginAsync(acme, name, default))?.Id);
    }

    [Theory, MemberData(nameof(DataFixture.Providers), MemberType = typeof(DataFixture))]
    public async Task Many_users_of_one_tenant_may_have_no_email(string provider) // security audit MED-21: SQL Server treats NULLs as equal in unique indexes
    {
        var store = new DataWebUserStore(fixture.Db(provider));
        var tenant = "t" + Id();
        Assert.True((await store.CreateAsync(User("a" + Id()) with { TenantId = tenant, Email = null }, default)).IsSuccess);
        Assert.True((await store.CreateAsync(User("b" + Id()) with { TenantId = tenant, Email = null }, default)).IsSuccess);
    }

    [Theory, MemberData(nameof(DataFixture.Providers), MemberType = typeof(DataFixture))]
    public async Task Concurrent_failed_sign_ins_are_all_counted_and_lock_the_account(string provider)
    {
        var store = new DataWebUserStore(fixture.Db(provider));
        var user = User("bob" + Id());
        await store.CreateAsync(user, default);
        var until = DateTimeOffset.UtcNow.AddMinutes(15);

        await Task.WhenAll(Enumerable.Range(0, 4).Select(_ => store.RecordFailedAccessAsync(user.Id, 5, until, default)));
        Assert.Equal(4, (await store.FindByIdAsync(user.Id, default))!.FailedAccessCount);

        var locked = await store.RecordFailedAccessAsync(user.Id, 5, until, default);
        Assert.Equal(0, locked!.FailedAccessCount);
        Assert.NotNull(locked.LockoutEnd);
        Assert.True(Math.Abs((locked.LockoutEnd!.Value - until).TotalSeconds) < 2);

        await store.ResetFailedAccessAsync(user.Id, default);
        Assert.Null((await store.FindByIdAsync(user.Id, default))!.LockoutEnd);
    }

    [Theory, MemberData(nameof(DataFixture.Providers), MemberType = typeof(DataFixture))]
    public async Task External_logins_link_to_users(string provider)
    {
        var store = new DataWebUserStore(fixture.Db(provider));
        var user = User("steam" + Id());
        await store.CreateAsync(user, default);
        var steamId = "7656119" + Id();

        Assert.Null(await store.FindByExternalLoginAsync("Steam", steamId, default));
        await store.AddExternalLoginAsync(user.Id, "Steam", steamId, default);
        Assert.Equal(user.Id, (await store.FindByExternalLoginAsync("steam", steamId, default))?.Id);
        Assert.Equal([new WebExternalLogin("steam", steamId)], await store.ListExternalLoginsAsync(user.Id, default));

        // Security audit HIGH-13: linking the same identity to another user moved it there.
        var other = User("thief" + Id());
        await store.CreateAsync(other, default);
        await store.AddExternalLoginAsync(other.Id, "steam", steamId, default);
        Assert.Equal(user.Id, (await store.FindByExternalLoginAsync("steam", steamId, default))?.Id);

        Assert.False(await store.RemoveExternalLoginAsync(user.Id, "discord", default));
        Assert.True(await store.RemoveExternalLoginAsync(user.Id, "STEAM", default));
        Assert.Null(await store.FindByExternalLoginAsync("steam", steamId, default));
        Assert.False(await store.RemoveExternalLoginAsync(user.Id, "steam", default));
    }

    [Theory, MemberData(nameof(DataFixture.Providers), MemberType = typeof(DataFixture))]
    public async Task Deleting_a_user_removes_the_row_and_its_external_logins(string provider)
    {
        var store = new DataWebUserStore(fixture.Db(provider));
        var user = User("gone" + Id());
        await store.CreateAsync(user, default);
        var steamId = "7656119" + Id();
        await store.AddExternalLoginAsync(user.Id, "steam", steamId, default);

        Assert.True(await store.DeleteAsync(user.Id, default));
        Assert.Null(await store.FindByIdAsync(user.Id, default));
        Assert.Null(await store.FindByExternalLoginAsync("steam", steamId, default));
        Assert.False(await store.DeleteAsync(user.Id, default));
    }

    [Theory, MemberData(nameof(DataFixture.Providers), MemberType = typeof(DataFixture))]
    public async Task Sessions_round_trip_list_per_user_and_expire(string provider)
    {
        var store = new DataWebSessionStore(fixture.Db(provider));
        var userId = Id();
        var now = DateTimeOffset.UtcNow;
        WebSessionRecord Session(DateTimeOffset expires) => new()
        {
            IdHash = Id() + Id(), CreatedAt = now, LastSeenAt = now, AbsoluteExpiresAt = expires, ExpiresAt = expires,
            CsrfSecret = "secret", UserId = userId, UserAgent = "Firefox", Persistent = true
        };
        var live = Session(now.AddHours(1));
        var old = Session(now.AddHours(-1));
        await store.SaveAsync(live, default);
        await store.SaveAsync(old, default);
        await store.SaveAsync(live with { LastSeenAt = now.AddMinutes(1) }, default);

        var loaded = await store.GetAsync(live.IdHash, default);
        Assert.Equal("Firefox", loaded?.UserAgent);
        Assert.True(loaded!.Persistent);
        Assert.Equal(2, (await store.ListForUserAsync(userId, default)).Count);

        Assert.True(await store.DeleteExpiredAsync(now, default) >= 1);
        Assert.Null(await store.GetAsync(old.IdHash, default));
        Assert.Equal(1, await store.DeleteForUserAsync(userId, default));
        Assert.Null(await store.GetAsync(live.IdHash, default));
    }

    [Theory, MemberData(nameof(DataFixture.Providers), MemberType = typeof(DataFixture))]
    public async Task Api_keys_are_found_by_prefix_and_listed_per_user(string provider)
    {
        var store = new DataWebApiKeyStore(fixture.Db(provider));
        var userId = Id();
        var key = new WebApiKey { Id = Id(), Prefix = Id(), SecretHash = "hash", Name = "bot", UserId = userId, Scopes = ["read"], CreatedAt = DateTimeOffset.UtcNow };
        await store.CreateAsync(key, default);

        Assert.Equal(["read"], (await store.FindByPrefixAsync(key.Prefix, default))!.Scopes);
        await store.UpdateAsync(key with { RevokedAt = DateTimeOffset.UtcNow }, default);
        Assert.NotNull((await store.FindByIdAsync(key.Id, default))!.RevokedAt);
        await store.UpdateAsync(key with { LastUsedAt = DateTimeOffset.UtcNow }, default); // stale copy from a concurrent touch
        Assert.NotNull((await store.FindByIdAsync(key.Id, default))!.RevokedAt);
        Assert.Single(await store.ListAsync(userId, default));
        Assert.Contains(await store.ListAsync(null, default), k => k.Id == key.Id);
    }

    [Theory, MemberData(nameof(DataFixture.Providers), MemberType = typeof(DataFixture))]
    public async Task A_revoke_racing_last_used_updates_stays_revoked(string provider) // security audit HIGH-14
    {
        var store = new DataWebApiKeyStore(fixture.Db(provider));
        var key = new WebApiKey { Id = Id(), Prefix = Id(), SecretHash = "hash", Name = "bot", CreatedAt = DateTimeOffset.UtcNow };
        await store.CreateAsync(key, default);

        var touches = Enumerable.Range(0, 5).Select(i => store.UpdateAsync(key with { LastUsedAt = DateTimeOffset.UtcNow.AddSeconds(i) }, default));
        await Task.WhenAll([.. touches, store.UpdateAsync(key with { RevokedAt = DateTimeOffset.UtcNow }, default)]);

        Assert.NotNull((await store.FindByIdAsync(key.Id, default))!.RevokedAt);
    }
}
