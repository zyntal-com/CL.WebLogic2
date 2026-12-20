using CL.WebLogic.Identity.Models;
using CL.WebLogic.Identity.Services;
using CL.WebLogic.Identity.Stores;
using CL.WebLogic.Realtime.Services;
using CL.WebLogic.Testing.Services;
using Microsoft.Extensions.DependencyInjection;

namespace CL.WebLogic.Identity.Tests;

public sealed class RealtimeGrantCheckTests
{
    [Fact]
    public async Task A_grant_revoked_or_expired_in_the_store_is_not_active() // security audit MED-03
    {
        var clock = new ManualTimeProvider(DateTimeOffset.UtcNow);
        var store = new InMemoryOidcGrantStore();
        var check = new WebOidcRealtimeGrantCheck(store, clock);
        await store.SaveGrantAsync(Grant("a", clock.GetUtcNow().AddHours(1)), default);
        await store.SaveGrantAsync(Grant("b", clock.GetUtcNow().AddHours(1)), default);

        Assert.True(await check.IsActiveAsync("a", default));
        await store.RevokeGrantAsync("a", clock.GetUtcNow(), default);
        Assert.False(await check.IsActiveAsync("a", default));
        Assert.False(await check.IsActiveAsync("unknown", default));

        Assert.True(await check.IsActiveAsync("b", default));
        clock.Advance(TimeSpan.FromHours(2));
        Assert.False(await check.IsActiveAsync("b", default));
    }

    [Fact]
    public async Task The_identity_provider_registers_the_check()
    {
        await using var site = await IdentityTestSite.StartAsync();
        Assert.Single(site.Host.Services.GetServices<IWebRealtimeGrantCheck>().OfType<WebOidcRealtimeGrantCheck>());
    }

    private static WebOidcGrant Grant(string id, DateTimeOffset expires) =>
        new() { Id = id, ClientId = "c", UserId = "u", Scopes = ["openid"], CreatedAt = expires.AddHours(-1), ExpiresAt = expires };
}
