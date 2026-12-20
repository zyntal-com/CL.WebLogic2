using CL.WebLogic.Auth.Tokens;
using CL.WebLogic.Configuration.Models;
using CL.WebLogic.Configuration.Services;
using CL.WebLogic.Realtime.Models;
using CL.WebLogic.Realtime.Services;
using CL.WebLogic.Security.Authorization;
using CL.WebLogic.Security.Identity;
using CL.WebLogic.Security.Sessions;
using CL.WebLogic.Testing.Services;
using CodeLogic.Core.Events;
using Microsoft.AspNetCore.DataProtection;

namespace CL.WebLogic.Tests.Realtime;

/// <summary>Security audit M6, M7, L30, L31 and L32.</summary>
public sealed class RealtimeAuditFixTests
{
    private sealed record OrderPlaced(string TenantId, string OrderId) : IEvent;

    private static (WebRealtimeHub Hub, FakeWebLogicContext Context, ManualTimeProvider Clock) CreateHub()
    {
        var context = new FakeWebLogicContext(new WebLogicConfig());
        var clock = new ManualTimeProvider(DateTimeOffset.UtcNow);
        return (new WebRealtimeHub(new InProcessRealtimeBackplane(), context.Config, context, clock), context, clock);
    }

    private static WebRealtimeConnection Connect(WebRealtimeHub hub, WebRealtimeIdentity identity, string ip = "10.0.0.1") =>
        hub.Connect(identity, new HashSet<string>(), WebRealtimeTransport.ServerSentEvents, ip, out _)!;

    private static List<string> Drain(WebRealtimeConnection connection)
    {
        var types = new List<string>();
        while (connection.TryRead(out var envelope))
            types.Add(envelope.Type);
        return types;
    }

    [Fact]
    public async Task Regression_Tenantless_internal_notices_only_reach_operators_without_a_tenant() // M6
    {
        var (hub, context, _) = CreateHub();
        using (context)
        using (hub)
        {
            var hostOperator = Connect(hub, new WebRealtimeIdentity { UserId = "op", Permissions = ["*"], IsInternal = true });
            var tenantOwner = Connect(hub, new WebRealtimeIdentity { UserId = "owner", TenantId = "t1", Permissions = ["*"], IsInternal = true });

            await hub.PublishAsync("weblogic.config.applied", null, WebRealtimeAudience.Internal);
            await hub.PublishToTenantAsync("t1", "t1.request", null, WebRealtimeAudience.Internal);

            Assert.Equal(["weblogic.config.applied"], Drain(hostOperator));
            Assert.Equal(["t1.request"], Drain(tenantOwner));
        }
    }

    [Fact]
    public async Task Regression_A_bridge_with_a_tenant_selector_publishes_to_that_tenant_only() // M6
    {
        var (hub, context, _) = CreateHub();
        using (context)
        using (hub)
        {
            var bridge = new WebRealtimeBridge(hub, context);
            using var subscription = bridge.Register<OrderPlaced>("orders.placed", _ => WebRealtimeAudience.Group("admins"), e => new { e.OrderId }, tenant: e => e.TenantId);
            var adminT1 = Connect(hub, new WebRealtimeIdentity { UserId = "a1", TenantId = "t1", Groups = ["admins"] });
            var adminT2 = Connect(hub, new WebRealtimeIdentity { UserId = "a2", TenantId = "t2", Groups = ["admins"] });

            await context.Events.PublishAsync(new OrderPlaced("t1", "o-1"));

            Assert.Equal(["orders.placed"], Drain(adminT1));
            Assert.Empty(Drain(adminT2));
        }
    }

    [Fact]
    public async Task Regression_A_message_published_while_resuming_is_sent_once() // L32
    {
        var (hub, context, _) = CreateHub();
        using (context)
        using (hub)
        {
            var watcher = Connect(hub, WebRealtimeIdentity.Anonymous);
            await hub.PublishAsync("a", null, WebRealtimeAudience.Public);
            watcher.TryRead(out var a);

            // The transport registers the connection, then replays: "b" lands in both the queue and the replay.
            var resumed = Connect(hub, WebRealtimeIdentity.Anonymous, "10.0.0.2");
            await hub.PublishAsync("b", null, WebRealtimeAudience.Public);
            Assert.Equal(["b"], hub.Replay(resumed, a.Id).Select(e => e.Type));
            Assert.Empty(Drain(resumed));

            await hub.PublishAsync("c", null, WebRealtimeAudience.Public);
            Assert.Equal(["c"], Drain(resumed));
        }
    }

    private sealed class SwitchableResolver : IWebPermissionResolver
    {
        public string[] Granted { get; set; } = ["posts.edit"];

        public ValueTask<IReadOnlyCollection<string>> ResolveAsync(WebIdentity identity, CancellationToken cancellationToken) =>
            ValueTask.FromResult<IReadOnlyCollection<string>>(Granted);
    }

    private sealed class FlakySessions(InMemoryWebSessionStore inner, string failing) : IWebSessionStore
    {
        public Task<WebSessionRecord?> GetAsync(string idHash, CancellationToken cancellationToken) =>
            idHash == failing ? throw new TaskCanceledException("store timeout") : inner.GetAsync(idHash, cancellationToken);

        public Task SaveAsync(WebSessionRecord record, CancellationToken cancellationToken) => inner.SaveAsync(record, cancellationToken);
        public Task DeleteAsync(string idHash, CancellationToken cancellationToken) => inner.DeleteAsync(idHash, cancellationToken);
        public Task<int> DeleteForUserAsync(string userId, CancellationToken cancellationToken) => inner.DeleteForUserAsync(userId, cancellationToken);
        public Task<int> DeleteExpiredAsync(DateTimeOffset now, CancellationToken cancellationToken) => inner.DeleteExpiredAsync(now, cancellationToken);
    }

    private static WebSessionRecord Session(string idHash, string userId, DateTimeOffset now) => new()
    {
        IdHash = idHash, UserId = userId, AuthStage = WebSessionAuthStage.Authenticated, CreatedAt = now, LastSeenAt = now,
        ExpiresAt = now.AddHours(1), AbsoluteExpiresAt = now.AddHours(8), CsrfSecret = "x"
    };

    [Fact]
    public async Task Regression_Connections_whose_rights_changed_or_credential_expired_close() // M7
    {
        var (hub, context, clock) = CreateHub();
        using (context)
        using (hub)
        {
            var resolver = new SwitchableResolver();
            var sessions = new InMemoryWebSessionStore();
            await sessions.SaveAsync(Session("s1", "ada", clock.GetUtcNow()), default);
            var monitor = new RealtimeSessionMonitor(hub, sessions, context.Config, context, clock, null, null, new WebPermissionService(resolver));
            var bearer = new WebIdentity { UserId = "bob", Scheme = WebAuthenticationSchemes.Bearer, Permissions = ["feed.read"] };

            var ada = Connect(hub, new WebRealtimeIdentity { UserId = "ada", SessionId = "s1", Permissions = ["posts.edit"] });
            var bob = Connect(hub, new WebRealtimeIdentity { UserId = "bob", Permissions = ["feed.read", "posts.edit"], Source = bearer, ExpiresAt = clock.GetUtcNow().AddMinutes(5) }, "10.0.0.2");
            Assert.Equal(0, await monitor.CheckAsync(default));

            resolver.Granted = []; // the app took posts.edit away from both
            Assert.Equal(2, await monitor.CheckAsync(default));
            Assert.True(ada.Closed.IsCancellationRequested);
            Assert.True(bob.Closed.IsCancellationRequested);

            var carol = Connect(hub, new WebRealtimeIdentity { UserId = "carol", Permissions = ["feed.read"], Source = bearer, ExpiresAt = clock.GetUtcNow().AddMinutes(5) }, "10.0.0.3");
            clock.Advance(TimeSpan.FromMinutes(6)); // the token expired
            Assert.Equal(1, await monitor.CheckAsync(default));
            Assert.True(carol.Closed.IsCancellationRequested);
        }
    }

    [Fact]
    public async Task Regression_One_failing_lookup_does_not_stop_the_round() // L30
    {
        var (hub, context, clock) = CreateHub();
        using (context)
        using (hub)
        {
            var store = new InMemoryWebSessionStore();
            await store.SaveAsync(Session("flaky", "u1", clock.GetUtcNow()), default);
            var monitor = new RealtimeSessionMonitor(hub, new FlakySessions(store, "flaky"), context.Config, context, clock);
            var flaky = Connect(hub, new WebRealtimeIdentity { UserId = "u1", SessionId = "flaky" });
            var revoked = Connect(hub, new WebRealtimeIdentity { UserId = "u2", SessionId = "gone" }, "10.0.0.2");

            Assert.Equal(1, await monitor.CheckAsync(default));
            Assert.True(revoked.Closed.IsCancellationRequested);
            Assert.False(flaky.Closed.IsCancellationRequested); // kept until its lookup works again
        }
    }

    [Fact]
    public async Task Regression_A_ticket_opens_nothing_once_its_session_ended() // L31
    {
        var clock = new ManualTimeProvider(DateTimeOffset.UtcNow);
        var sessions = new InMemoryWebSessionStore();
        await sessions.SaveAsync(Session("live", "ada", clock.GetUtcNow()), default);
        var tickets = new WebRealtimeTickets(new EphemeralDataProtectionProvider(), new WebLogicConfigHolder(new WebLogicConfig()),
            new InMemoryOneTimeUseStore(clock), clock, null, null, sessions);
        var ada = new WebRealtimeIdentity { UserId = "ada", SessionId = "live" };

        Assert.NotNull(await tickets.RedeemAsync(tickets.Issue(ada).Ticket, default));
        var revoked = tickets.Issue(ada).Ticket;
        await sessions.DeleteAsync("live", default);
        Assert.Null(await tickets.RedeemAsync(revoked, default));
    }

    [Fact]
    public async Task A_ticket_keeps_the_credential_expiry_and_the_source_identity() // M7
    {
        var clock = new ManualTimeProvider(DateTimeOffset.UtcNow);
        var tickets = new WebRealtimeTickets(new EphemeralDataProtectionProvider(), new WebLogicConfigHolder(new WebLogicConfig()), new InMemoryOneTimeUseStore(clock), clock);
        var source = new WebIdentity { UserId = "bob", Scheme = WebAuthenticationSchemes.Bearer, Permissions = ["feed.read"], Scopes = ["read"] };
        var bob = new WebRealtimeIdentity { UserId = "bob", Permissions = ["feed.read", "extra"], Source = source, ExpiresAt = clock.GetUtcNow().AddSeconds(30) };

        var read = await tickets.RedeemAsync(tickets.Issue(bob).Ticket, default);
        Assert.Equal(bob.ExpiresAt!.Value.ToUnixTimeSeconds(), read!.ExpiresAt!.Value.ToUnixTimeSeconds());
        Assert.Equal(["feed.read"], read.Source!.Permissions);
        Assert.Equal(["read"], read.Source.Scopes);

        var late = tickets.Issue(bob).Ticket;
        clock.Advance(TimeSpan.FromSeconds(31)); // the ticket is still valid (60 s), the token is not
        Assert.Null(await tickets.RedeemAsync(late, default));
    }
}
