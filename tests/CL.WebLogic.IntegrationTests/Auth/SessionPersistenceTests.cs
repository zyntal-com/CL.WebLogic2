using System.Net;
using CL.WebLogic.Auth.Users;
using CL.WebLogic.Hosting.Services;
using CL.WebLogic.Results;
using CL.WebLogic.Routing.Models;
using CL.WebLogic.Routing.Services;
using CL.WebLogic.Security.Audit;
using CL.WebLogic.Security.Sessions;
using CL.WebLogic.Testing.Services;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;

namespace CL.WebLogic.IntegrationTests.Auth;

/// <summary>How sessions are written back: revocation during a request, refresh after a stamp change, failing stores, IP binding.</summary>
public sealed class SessionPersistenceTests
{
    [Fact]
    public async Task Regression_a_session_revoked_while_the_request_ran_is_not_recreated()
    {
        // Security audit H3: the write-back was an upsert, so a slow request brought the session back.
        await using var host = await StartAsync();
        await AuthTestSite.CreateUserAsync(host);
        Assert.Equal("Succeeded", await AuthTestSite.LoginAsync(host.Client));

        var response = await AuthTestSite.PostRawAsync(host.Client, "/test/revoked-mid-request", new { });
        response.EnsureSuccessStatusCode();

        Assert.Null(await AuthTestSite.MeAsync(host.Client));
        Assert.Equal(0, ((InMemoryWebSessionStore)host.Services.GetRequiredService<IWebSessionStore>()).Count);
    }

    [Fact]
    public async Task Regression_a_refresh_of_a_session_revoked_meanwhile_does_not_save_a_new_one()
    {
        await using var host = await StartAsync();
        await AuthTestSite.CreateUserAsync(host);
        Assert.Equal("Succeeded", await AuthTestSite.LoginAsync(host.Client));

        Assert.Equal("True", await AuthTestSite.PostAsync(host.Client, "/test/revoked-then-refresh", new { }));

        Assert.Null(await AuthTestSite.MeAsync(host.Client));
        Assert.Equal(0, ((InMemoryWebSessionStore)host.Services.GetRequiredService<IWebSessionStore>()).Count);
    }

    [Fact]
    public async Task Regression_refresh_after_a_stamp_change_elsewhere_ends_the_session()
    {
        // Security audit M8: a stolen session adopted the new stamp by refreshing and outlived the change.
        await using var host = await StartAsync(c => c.Auth.SecurityStampCheckMinutes = 60);
        var user = await AuthTestSite.CreateUserAsync(host);
        var thief = host.CreateClient();
        Assert.Equal("Succeeded", await AuthTestSite.LoginAsync(thief));
        Assert.NotNull(await AuthTestSite.MeAsync(thief)); // stamp checked now; not again for an hour

        var users = host.Services.GetRequiredService<IWebUserStore>();
        await users.UpdateAsync((await users.FindByIdAsync(user.Id, default))! with { SecurityStamp = WebUser.NewStamp() }, default);

        Assert.Equal("False", await AuthTestSite.PostAsync(thief, "/auth/refresh", new { }));
        Assert.Null(await AuthTestSite.MeAsync(thief));
    }

    [Fact]
    public async Task Regression_values_do_not_carry_over_to_another_user()
    {
        // Security audit L5.
        await using var host = await StartAsync();
        await AuthTestSite.CreateUserAsync(host);
        await AuthTestSite.CreateUserAsync(host, "bob");

        await AuthTestSite.PostAsync(host.Client, "/test/value", new { token = "anonymous cart" });
        Assert.Equal("Succeeded", await AuthTestSite.LoginAsync(host.Client));
        Assert.Equal("anonymous cart", await AuthTestSite.PostAsync(host.Client, "/test/value", new { })); // kept for the user who signs in

        await AuthTestSite.PostAsync(host.Client, "/test/value", new { token = "alice's cart" });
        Assert.Equal("Succeeded", await AuthTestSite.LoginAsync(host.Client, "bob"));
        Assert.Equal("", await AuthTestSite.PostAsync(host.Client, "/test/value", new { }));
    }

    [Fact]
    public async Task Regression_a_failing_store_cannot_keep_a_signed_out_browser_signed_in()
    {
        // Security audit L6: one catch around everything skipped the cookie when a delete failed.
        await using var host = await StartAsync(web: w => w.UseSessionStore<FlakySessionStore>());
        await AuthTestSite.CreateUserAsync(host);
        await AuthTestSite.CreateUserAsync(host, "bob");
        var store = (FlakySessionStore)host.Services.GetRequiredService<IWebSessionStore>();

        Assert.Equal("Succeeded", await AuthTestSite.LoginAsync(host.Client));
        store.FailDeletes = true;
        await AuthTestSite.PostAsync(host.Client, "/auth/logout", new { });
        Assert.Null(await AuthTestSite.MeAsync(host.Client));

        store.FailDeletes = false;
        Assert.Equal("Succeeded", await AuthTestSite.LoginAsync(host.Client));
        store.FailDeletes = true;
        Assert.Equal("Succeeded", await AuthTestSite.LoginAsync(host.Client, "bob"));
        Assert.Equal("bob", await UserIdNameAsync(host, host.Client));

        store.FailSaves = true;
        Assert.Equal("Succeeded", await AuthTestSite.LoginAsync(host.Client));
        Assert.Null(await AuthTestSite.MeAsync(host.Client)); // not still bob
    }

    [Fact]
    public async Task Regression_ip_bound_sessions_do_not_depend_on_a_per_process_key()
    {
        // Security audit L7: the binding used the audit IP hasher, random per process without IpHashKey.
        await using var host = await StartAsync(c => c.Security.Session.BindToClientIp = true,
            w => w.Services.Replace(ServiceDescriptor.Singleton<IWebIpHasher, NewKeyEveryTimeHasher>()));
        await AuthTestSite.CreateUserAsync(host);

        Assert.Equal("Succeeded", await AuthTestSite.LoginAsync(host.Client));
        Assert.NotNull(await AuthTestSite.MeAsync(host.Client));
    }

    private static async Task<string?> UserIdNameAsync(WebLogicTestHost host, HttpClient client)
    {
        var id = (await AuthTestSite.MeAsync(client))?.GetProperty("user").GetString();
        return id is null ? null : (await host.Services.GetRequiredService<IWebUserStore>().FindByIdAsync(id, default))?.UserName;
    }

    private static Task<WebLogicTestHost> StartAsync(Action<CL.WebLogic.Configuration.Models.WebLogicConfig>? configure = null, Action<WebLogicBuilder>? web = null) =>
        AuthTestSite.StartAsync(configure, w =>
        {
            w.AddContributor(new DelegateContributor(Routes), new WebContributorDescriptor { Id = "tests.session-persistence", Name = "Session persistence" });
            web?.Invoke(w);
        });

    private sealed record Body(string? Token);

    private static void Routes(WebContributionBuilder b)
    {
        // Another device signs the user out everywhere while this request is still running.
        b.MapApi("/test/revoked-mid-request", async (r, ct) =>
        {
            await r.GetRequiredService<IWebSessionStore>().DeleteForUserAsync(r.Identity.UserId!, ct);
            r.Session.SetString("late", "write");
            return WebResult.Text("ok");
        }, "POST");
        b.MapApi("/test/revoked-then-refresh", async (r, ct) =>
        {
            await r.GetRequiredService<IWebSessionStore>().DeleteForUserAsync(r.Identity.UserId!, ct);
            return WebResult.Json(new Dictionary<string, string> { ["status"] = (await r.Auth.RefreshAsync(ct)).ToString() });
        }, "POST");
        b.MapApi("/test/value", async (r, ct) =>
        {
            if ((await r.ReadJsonAsync<Body>(ct))?.Token is { } value)
                r.Session.SetString("cart", value);
            return WebResult.Json(new Dictionary<string, string> { ["status"] = r.Session.GetString("cart") ?? "" });
        }, "POST").AllowAnonymous();
    }

    private sealed class FlakySessionStore : IWebSessionStore, CL.WebLogic.Security.Services.IWebDevelopmentStore
    {
        private readonly InMemoryWebSessionStore _inner = new();

        public bool FailDeletes { get; set; }

        public bool FailSaves { get; set; }

        public Task<WebSessionRecord?> GetAsync(string idHash, CancellationToken cancellationToken) => _inner.GetAsync(idHash, cancellationToken);

        public Task SaveAsync(WebSessionRecord record, CancellationToken cancellationToken) =>
            FailSaves ? throw new InvalidOperationException("store down") : _inner.SaveAsync(record, cancellationToken);

        public Task DeleteAsync(string idHash, CancellationToken cancellationToken) =>
            FailDeletes ? throw new InvalidOperationException("store down") : _inner.DeleteAsync(idHash, cancellationToken);

        public Task<int> DeleteForUserAsync(string userId, CancellationToken cancellationToken) => _inner.DeleteForUserAsync(userId, cancellationToken);

        public Task<int> DeleteExpiredAsync(DateTimeOffset now, CancellationToken cancellationToken) => _inner.DeleteExpiredAsync(now, cancellationToken);
    }

    private sealed class NewKeyEveryTimeHasher : IWebIpHasher
    {
        public string? Hash(IPAddress? address) => address is null ? null : Guid.NewGuid().ToString("N");
    }
}
