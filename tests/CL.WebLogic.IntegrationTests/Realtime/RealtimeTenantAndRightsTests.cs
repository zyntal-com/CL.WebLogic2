using CL.WebLogic.Auth.Events;
using CL.WebLogic.Hosting.Services;
using CL.WebLogic.IntegrationTests.Security;
using CL.WebLogic.Realtime.Models;
using CL.WebLogic.Realtime.Services;
using CL.WebLogic.Security.Identity;
using CL.WebLogic.Testing.Services;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;

namespace CL.WebLogic.IntegrationTests.Realtime;

/// <summary>Security audit L29 (tenants of realtime identities) and M7 (rights re-checked while connected).</summary>
public sealed class RealtimeTenantAndRightsTests
{
    private const string Sse = "/_weblogic/realtime/sse";

    public sealed class SwitchableResolver : IWebPermissionResolver
    {
        private string[] _granted = ["reports.read"];

        public string[] Granted
        {
            get => Volatile.Read(ref _granted);
            set => Volatile.Write(ref _granted, value);
        }

        public ValueTask<IReadOnlyCollection<string>> ResolveAsync(WebIdentity identity, CancellationToken cancellationToken) =>
            ValueTask.FromResult<IReadOnlyCollection<string>>(Granted);
    }

    private static WebRealtimeHub Hub(WebLogicTestHost host) => host.Services.GetRequiredService<WebRealtimeHub>();

    private static HttpClient OnHost(WebLogicTestHost host, string hostName)
    {
        var client = host.CreateClient();
        client.DefaultRequestHeaders.Host = hostName;
        return client;
    }

    [Fact]
    public async Task Regression_Anonymous_visitors_get_the_hosts_tenant_and_tenantless_users_are_not_moved_into_it()
    {
        await using var host = await SecurityTestSite.StartAsync(web: web => web.UseHostTenants(new Dictionary<string, string> { ["a.test"] = "ta", ["b.test"] = "tb" }));

        await using var visitorA = await SseStream.OpenAsync(OnHost(host, "a.test"), Sse);
        await using var visitorB = await SseStream.OpenAsync(OnHost(host, "b.test"), Sse);
        await Hub(host).PublishToTenantAsync("ta", "for-a", null, WebRealtimeAudience.Public);
        await Hub(host).PublishAsync("done", null, WebRealtimeAudience.Public);
        Assert.Equal(["for-a", "done"], await visitorA.TypesUntilAsync("done"));
        Assert.Equal(["done"], await visitorB.TypesUntilAsync("done"));

        // A session without a tenant on a tenant's host fails the same-tenant rule: it connects as a visitor of that tenant.
        var user = OnHost(host, "a.test");
        await user.GetAsync("/signin?user=global&perms=weblogic.internal");
        await using var stream = await SseStream.OpenAsync(user, Sse);
        Assert.Equal(3, Hub(host).ConnectionCount);
        Assert.All(Hub(host).Connections, c => Assert.False(c.Identity.IsAuthenticated || c.Identity.IsInternal));
        Assert.Equal(2, Hub(host).Connections.Count(c => c.Identity.TenantId == "ta"));
    }

    [Fact]
    public async Task Regression_A_lockout_closes_the_users_connections()
    {
        await using var host = await SecurityTestSite.StartAsync();
        await host.Client.GetAsync("/signin?user=u1");
        await using var stream = await SseStream.OpenAsync(host.Client, Sse);
        await using var bystander = await SseStream.OpenAsync(host.CreateClient(), Sse);

        await host.Context.Events.PublishAsync(new UserLockedOutEvent("u1", DateTimeOffset.UtcNow.AddMinutes(15)));

        Assert.Null(await stream.NextAsync(TimeSpan.FromSeconds(3)));
        Assert.Equal(1, Hub(host).ConnectionCount);
    }

    [Fact]
    public async Task Regression_A_connection_closes_when_the_users_permissions_change()
    {
        await using var host = await SecurityTestSite.StartAsync(web: web => web.UsePermissionResolver<SwitchableResolver>());
        await host.Client.GetAsync("/signin?user=u1");
        await using var stream = await SseStream.OpenAsync(host.Client, Sse);
        Assert.Contains("reports.read", Hub(host).Connections.Single().Identity.Permissions);
        var monitor = host.Services.GetServices<IHostedService>().OfType<RealtimeSessionMonitor>().Single();
        Assert.Equal(0, await monitor.CheckAsync(default));

        ((SwitchableResolver)host.Services.GetRequiredService<IWebPermissionResolver>()).Granted = [];

        Assert.Equal(1, await monitor.CheckAsync(default));
        Assert.Null(await stream.NextAsync(TimeSpan.FromSeconds(3)));
        Assert.Equal(0, Hub(host).ConnectionCount);
    }
}
