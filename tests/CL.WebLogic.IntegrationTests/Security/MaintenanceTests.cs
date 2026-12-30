using System.Net;
using CL.WebLogic.Configuration.Models;
using CL.WebLogic.Maintenance.Models;
using CL.WebLogic.Maintenance.Services;
using CL.WebLogic.Testing.Services;
using Microsoft.Extensions.DependencyInjection;

namespace CL.WebLogic.IntegrationTests.Security;

public sealed class MaintenanceTests
{
    private static Task<WebLogicTestHost> StartAsync(Action<WebLogicConfig>? configure = null) =>
        SecurityTestSite.StartAsync(config =>
        {
            config.Security.LoginPath = "/signin";
            configure?.Invoke(config);
        });

    private static WebMaintenanceMode Mode(WebLogicTestHost host) => host.Services.GetRequiredService<WebMaintenanceMode>();

    [Fact]
    public async Task It_is_off_until_turned_on_and_can_be_turned_off_again_without_a_restart()
    {
        await using var host = await StartAsync();
        Assert.Equal(HttpStatusCode.OK, (await host.Client.GetAsync("/public")).StatusCode);

        await Mode(host).TurnOnAsync(TimeSpan.FromSeconds(90), default);
        var closed = await host.Client.GetAsync("/public");
        Assert.Equal(HttpStatusCode.ServiceUnavailable, closed.StatusCode);
        Assert.Equal("90", closed.Headers.GetValues("Retry-After").Single());
        Assert.Equal("no-store", closed.Headers.CacheControl!.ToString());
        Assert.Equal("text/html", closed.Content.Headers.ContentType!.MediaType);
        Assert.Contains("503", await closed.Content.ReadAsStringAsync(), StringComparison.Ordinal);

        // Anonymous visitors get 503, not a redirect to sign in; so do unknown addresses and posts.
        Assert.Equal(HttpStatusCode.ServiceUnavailable, (await host.Client.GetAsync("/secure")).StatusCode);
        Assert.Equal(HttpStatusCode.ServiceUnavailable, (await host.Client.PostAsync("/submit", null)).StatusCode);
        var api = await host.Client.GetAsync("/api/secure");
        Assert.Equal(HttpStatusCode.ServiceUnavailable, api.StatusCode);
        Assert.Equal("application/problem+json", api.Content.Headers.ContentType!.MediaType);

        await Mode(host).TurnOffAsync(default);
        Assert.Equal(HttpStatusCode.OK, (await host.Client.GetAsync("/public")).StatusCode);
    }

    [Fact]
    public async Task Health_checks_the_sign_in_page_and_listed_paths_stay_open()
    {
        await using var host = await StartAsync(c => c.Maintenance.AllowPaths = ["/session"]);
        await Mode(host).TurnOnAsync(null, default);

        Assert.Equal(HttpStatusCode.OK, (await host.Client.GetAsync("/_weblogic/health/live")).StatusCode);
        Assert.Equal(HttpStatusCode.OK, (await host.Client.GetAsync("/signin")).StatusCode);
        Assert.Equal(HttpStatusCode.OK, (await host.Client.GetAsync("/session/get")).StatusCode);
        Assert.Equal(HttpStatusCode.OK, (await host.Client.GetAsync("/_weblogic/csrf")).StatusCode);
        // Whole segments only.
        Assert.Equal(HttpStatusCode.ServiceUnavailable, (await host.Client.GetAsync("/signinx")).StatusCode);
        Assert.Equal("300", (await host.Client.GetAsync("/public")).Headers.GetValues("Retry-After").Single());
    }

    [Theory]
    [InlineData("groups=admins", HttpStatusCode.OK)]
    [InlineData("perms=site.maintenance", HttpStatusCode.OK)]
    [InlineData("groups=members&perms=posts.edit", HttpStatusCode.ServiceUnavailable)]
    public async Task Only_chosen_admins_get_through(string who, HttpStatusCode expected)
    {
        await using var host = await StartAsync(c =>
        {
            c.Maintenance.AllowGroups = ["admins"];
            c.Maintenance.AllowPermissions = ["site.maintenance"];
        });
        await Mode(host).TurnOnAsync(null, default);

        await host.Client.GetAsync("/signin?" + who);
        Assert.Equal(expected, (await host.Client.GetAsync("/secure")).StatusCode);
    }

    [Fact]
    public async Task With_nobody_chosen_a_signed_in_user_is_kept_out()
    {
        await using var host = await StartAsync();
        await host.Client.GetAsync("/signin?groups=admins");
        await Mode(host).TurnOnAsync(null, default);
        Assert.Equal(HttpStatusCode.ServiceUnavailable, (await host.Client.GetAsync("/secure")).StatusCode);
    }

    [Fact]
    public async Task The_config_setting_turns_it_on_and_code_cannot_turn_it_off()
    {
        await using var host = await StartAsync(c =>
        {
            c.Maintenance.Enabled = true;
            c.Maintenance.RetryAfterSeconds = 120;
        });
        await Mode(host).TurnOffAsync(default);
        var closed = await host.Client.GetAsync("/public");
        Assert.Equal(HttpStatusCode.ServiceUnavailable, closed.StatusCode);
        Assert.Equal("120", closed.Headers.GetValues("Retry-After").Single());
    }

    private sealed class FlakyStore : IWebMaintenanceStore
    {
        public WebMaintenanceState? State { get; set; }
        public bool Down { get; set; }
        public int Reads { get; private set; }

        public ValueTask<WebMaintenanceState?> GetAsync(CancellationToken cancellationToken)
        {
            Reads++;
            return Down ? throw new InvalidOperationException("The database is down.") : ValueTask.FromResult(State);
        }

        public Task SaveAsync(WebMaintenanceState? state, CancellationToken cancellationToken)
        {
            State = state;
            return Task.CompletedTask;
        }
    }

    [Theory]
    [InlineData(false, HttpStatusCode.OK)]
    [InlineData(true, HttpStatusCode.ServiceUnavailable)]
    public async Task A_failing_store_leaves_health_checks_open_and_the_config_setting_in_charge(bool enabled, HttpStatusCode pages)
    {
        var store = new FlakyStore { Down = true };
        await using var host = await SecurityTestSite.StartAsync(c =>
        {
            c.Security.LoginPath = "/signin";
            c.Maintenance.Enabled = enabled;
        }, web => web.Services.AddSingleton<IWebMaintenanceStore>(store));

        Assert.Equal(HttpStatusCode.OK, (await host.Client.GetAsync("/_weblogic/health/live")).StatusCode);
        Assert.Equal(HttpStatusCode.OK, (await host.Client.GetAsync("/signin")).StatusCode);
        Assert.Equal(0, store.Reads); // what is always open does not ask
        Assert.Equal(pages, (await host.Client.GetAsync("/public")).StatusCode);
    }

    [Fact]
    public async Task A_store_that_stops_answering_keeps_its_last_state()
    {
        var store = new FlakyStore();
        await using var host = await SecurityTestSite.StartAsync(web: web => web.Services.AddSingleton<IWebMaintenanceStore>(store));
        store.State = new WebMaintenanceState(null, TimeSpan.FromSeconds(60));
        Assert.Equal(HttpStatusCode.ServiceUnavailable, (await host.Client.GetAsync("/public")).StatusCode);

        store.Down = true;

        Assert.Equal(HttpStatusCode.ServiceUnavailable, (await host.Client.GetAsync("/public")).StatusCode);
    }

    [Theory]
    [InlineData("/")]
    [InlineData("//host")]
    [InlineData("admin")]
    public void An_allow_path_that_is_not_below_the_root_is_refused(string path)
    {
        var config = new WebLogicConfig { Maintenance = { AllowPaths = [path] } };
        Assert.False(config.Validate().IsValid);
    }
}
