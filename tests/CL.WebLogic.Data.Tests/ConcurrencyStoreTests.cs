using CL.WebLogic.Auth.Users;
using CL.WebLogic.Configuration.Models;
using CL.WebLogic.Dashboard.Models;
using CL.WebLogic.Data.Stores;
using CL.WebLogic.Security.RateLimiting;
using CL.WebLogic.Security.Sessions;
using CL.WebLogic.Testing.Services;

namespace CL.WebLogic.Data.Tests;

/// <summary>The stores whose whole point is that only one caller wins, on any number of nodes.</summary>
[Collection(DataTestGroup.Name)]
public sealed class ConcurrencyStoreTests(DataFixture fixture)
{
    private static string Id() => Guid.NewGuid().ToString("N")[..12];

    [Theory, MemberData(nameof(DataFixture.Providers), MemberType = typeof(DataFixture))]
    public async Task A_recovery_code_is_consumed_exactly_once(string provider)
    {
        var store = new DataWebRecoveryCodeStore(fixture.Db(provider));
        var userId = Id();
        await store.ReplaceAsync(userId, ["h1", "h2", "h3"], default);
        Assert.Equal(3, await store.CountAsync(userId, default));

        var wins = await Task.WhenAll(Enumerable.Range(0, 10).Select(_ => store.TryConsumeAsync(userId, "h2", default)));
        Assert.Single(wins, w => w);
        Assert.Equal(2, await store.CountAsync(userId, default));
        Assert.False(await store.TryConsumeAsync(Id(), "h1", default)); // another user's code

        await store.ReplaceAsync(userId, ["n1"], default);
        Assert.Equal(1, await store.CountAsync(userId, default));
    }

    [Theory, MemberData(nameof(DataFixture.Providers), MemberType = typeof(DataFixture))]
    public async Task A_one_time_key_is_used_once_until_it_expires(string provider)
    {
        var clock = new ManualTimeProvider(DateTimeOffset.UtcNow);
        var store = new DataWebOneTimeUseStore(fixture.Db(provider), clock);
        var key = "totp:" + Id() + ":123456";

        var wins = await Task.WhenAll(Enumerable.Range(0, 10).Select(_ => store.TryUseAsync(key, clock.GetUtcNow().AddMinutes(2), default).AsTask()));
        Assert.Single(wins, w => w);
        Assert.False(await store.TryUseAsync(key, clock.GetUtcNow().AddMinutes(2), default));
        Assert.False(await store.TryUseAsync(Id(), clock.GetUtcNow().AddSeconds(-1), default)); // already expired

        clock.Advance(TimeSpan.FromMinutes(3));
        Assert.True(await store.TryUseAsync(key, clock.GetUtcNow().AddMinutes(2), default));
    }

    [Theory, MemberData(nameof(DataFixture.Providers), MemberType = typeof(DataFixture))]
    public async Task A_token_bucket_allows_exactly_its_capacity_under_concurrency_and_refills(string provider)
    {
        var clock = new ManualTimeProvider(DateTimeOffset.UtcNow);
        var store = new DataWebRateLimitStore(fixture.Db(provider), clock);
        var rule = new RateLimitRule("test", 5, 1, RateLimitPartition.Ip);
        var key = "ip:" + Id();

        var decisions = await Task.WhenAll(Enumerable.Range(0, 20).Select(_ => store.TryAcquireAsync(key, rule, default).AsTask()));
        Assert.Equal(5, decisions.Count(d => d.Allowed));
        Assert.All(decisions.Where(d => !d.Allowed), d => Assert.True(d.RetryAfter > TimeSpan.Zero));
        Assert.Contains(decisions, d => d.Allowed && d.Remaining == 0);

        clock.Advance(TimeSpan.FromSeconds(2));
        var refilled = await store.TryAcquireAsync(key, rule, default);
        Assert.True(refilled.Allowed);
        Assert.Equal(1, refilled.Remaining);
        Assert.True((await store.TryAcquireAsync("ip:" + Id(), rule, default)).Allowed); // another client
    }

    // MySQL locks the gap a new key falls into, so writers of different new keys can deadlock each other.
    [Theory, MemberData(nameof(DataFixture.Providers), MemberType = typeof(DataFixture))]
    public async Task Concurrent_writers_of_different_new_keys_all_succeed(string provider)
    {
        var db = fixture.Db(provider);
        var oneTime = new DataWebOneTimeUseStore(db);
        var sessions = new DataWebSessionStore(db);
        var expires = DateTimeOffset.UtcNow.AddMinutes(5);

        for (var round = 0; round < 5; round++)
        {
            var uses = await Task.WhenAll(Enumerable.Range(0, 20).Select(_ => oneTime.TryUseAsync(Id(), expires, default).AsTask()));
            Assert.All(uses, Assert.True);

            var records = Enumerable.Range(0, 20).Select(_ => new WebSessionRecord
            {
                IdHash = Guid.NewGuid().ToString("N"), CreatedAt = expires, LastSeenAt = expires,
                AbsoluteExpiresAt = expires, ExpiresAt = expires, CsrfSecret = "secret"
            }).ToList();
            await Task.WhenAll(records.Select(r => sessions.SaveAsync(r, default)));
            foreach (var record in records)
                Assert.NotNull(await sessions.GetAsync(record.IdHash, default));
        }
    }

    [Theory, MemberData(nameof(DataFixture.Providers), MemberType = typeof(DataFixture))]
    public async Task Only_one_of_two_editors_saving_the_same_version_wins(string provider)
    {
        var store = new DataWebDashboardLayoutStore(fixture.Db(provider));
        var layout = new WebDashboardLayout { OwnerKey = "user:" + Id(), DashboardKey = "home", Items = [new WebDashboardItem { InstanceId = "a", WidgetName = "clock" }] };

        var created = await Task.WhenAll(Enumerable.Range(0, 5).Select(_ => store.SaveAsync(layout, 0, default).AsTask()));
        Assert.Single(created, r => r.IsSuccess);
        Assert.Equal(1, (await store.GetAsync(layout.OwnerKey, "home", default))!.Version);

        var updates = await Task.WhenAll(Enumerable.Range(0, 5).Select(_ => store.SaveAsync(layout, 1, default).AsTask()));
        Assert.Single(updates, r => r.IsSuccess);
        Assert.Equal(2, (await store.GetAsync(layout.OwnerKey, "home", default))!.Version);
        Assert.False((await store.SaveAsync(layout, 1, default)).IsSuccess); // stale
    }

    [Theory, MemberData(nameof(DataFixture.Providers), MemberType = typeof(DataFixture))]
    public async Task A_session_update_never_recreates_a_deleted_session(string provider) // security audit H3
    {
        var store = new DataWebSessionStore(fixture.Db(provider));
        var now = DateTimeOffset.UtcNow;
        var session = new WebSessionRecord
        {
            IdHash = Id() + Id(), CreatedAt = now, LastSeenAt = now, AbsoluteExpiresAt = now.AddHours(1), ExpiresAt = now.AddHours(1),
            CsrfSecret = "secret", UserId = Id()
        };
        Assert.False(await store.UpdateAsync(session, default));
        Assert.Null(await store.GetAsync(session.IdHash, default));

        await store.SaveAsync(session, default);
        Assert.True(await store.UpdateAsync(session with { UserAgent = "Firefox" }, default));
        Assert.True(await store.UpdateAsync(session with { UserAgent = "Firefox" }, default)); // unchanged row: still there
        Assert.Equal("Firefox", (await store.GetAsync(session.IdHash, default))!.UserAgent);

        await store.DeleteAsync(session.IdHash, default);
        Assert.False(await store.UpdateAsync(session with { LastSeenAt = now.AddMinutes(1) }, default));
        Assert.Null(await store.GetAsync(session.IdHash, default));
    }

    [Theory, MemberData(nameof(DataFixture.Providers), MemberType = typeof(DataFixture))]
    public async Task Updating_a_user_from_a_stale_copy_keeps_the_lockout_state(string provider) // security audit MED-21
    {
        var store = new DataWebUserStore(fixture.Db(provider));
        var user = new WebUser { Id = Id(), UserName = "carl" + Id() };
        await store.CreateAsync(user, default);
        var stale = (await store.FindByIdAsync(user.Id, default))!;

        var until = DateTimeOffset.UtcNow.AddMinutes(15);
        await store.RecordFailedAccessAsync(user.Id, 5, until, default);
        await store.RecordFailedAccessAsync(user.Id, 2, until, default); // locks
        await store.RecordFailedAccessAsync(user.Id, 5, until, default);
        await store.UpdateAsync(stale with { PasswordHash = "rehashed" }, default);

        var current = (await store.FindByIdAsync(user.Id, default))!;
        Assert.Equal("rehashed", current.PasswordHash);
        Assert.Equal(1, current.FailedAccessCount);
        Assert.NotNull(current.LockoutEnd);
    }

    [Theory, MemberData(nameof(DataFixture.Providers), MemberType = typeof(DataFixture))]
    public async Task All_external_logins_of_a_user_can_be_removed(string provider)
    {
        var store = new DataWebUserStore(fixture.Db(provider));
        var user = new WebUser { Id = Id(), UserName = "dora" + Id() };
        var other = new WebUser { Id = Id(), UserName = "erik" + Id() };
        await store.CreateAsync(user, default);
        await store.CreateAsync(other, default);
        await store.AddExternalLoginAsync(user.Id, "steam", "s" + user.Id, default);
        await store.AddExternalLoginAsync(user.Id, "github", "g" + user.Id, default);
        await store.AddExternalLoginAsync(other.Id, "steam", "s" + other.Id, default);

        Assert.Equal(2, await store.RemoveExternalLoginsAsync(user.Id, default));
        Assert.Null(await store.FindByExternalLoginAsync("steam", "s" + user.Id, default));
        Assert.Null(await store.FindByExternalLoginAsync("github", "g" + user.Id, default));
        Assert.Equal(other.Id, (await store.FindByExternalLoginAsync("steam", "s" + other.Id, default))?.Id);
    }
}
