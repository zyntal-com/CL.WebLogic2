using CL.WebLogic.Configuration.Models;
using CL.WebLogic.Dashboard.Models;
using CL.WebLogic.Dashboard.Services;
using CL.WebLogic.Testing.Services;
using CL.WebLogic.Widgets.Models;
using CL.WebLogic.Widgets.Services;
using CodeLogic.Core.Logging;
using Microsoft.Extensions.DependencyInjection;

namespace CL.WebLogic.IntegrationTests.Hosting;

/// <summary>The built-in widget and dashboard stores are in every app: they warn when used, not at startup.</summary>
public sealed class UnusedStoreWarningTests
{
    [Theory]
    [InlineData("Production")]
    [InlineData("Development")]
    public async Task Warns_once_on_the_first_save_outside_development(string environment)
    {
        var config = new WebLogicConfig();
        config.Security.AllowDevelopmentStores = true;
        await using var host = await WebLogicTestHost.StartAsync(new WebLogicTestHostOptions { EnvironmentName = environment, Config = config });
        int Warnings(string contract) => host.Context.Log.Entries.Count(e => e.Level == LogLevel.Warning
            && e.Message.StartsWith("In-memory stores are used for", StringComparison.Ordinal) && e.Message.Contains(contract, StringComparison.Ordinal));
        Assert.Equal(0, Warnings(nameof(IWebWidgetSettingsStore)));
        Assert.Equal(0, Warnings(nameof(IWebDashboardLayoutStore)));

        var widgets = host.Services.GetRequiredService<IWebWidgetSettingsStore>();
        var dashboards = host.Services.GetRequiredService<IWebDashboardLayoutStore>();
        var settings = new WebWidgetSettings("owner", "one", "clock", new Dictionary<string, string>(), DateTimeOffset.UtcNow);
        for (var i = 0; i < 2; i++)
        {
            await widgets.SaveAsync(settings, default);
            await dashboards.SaveAsync(new WebDashboardLayout { OwnerKey = "owner", DashboardKey = "home" }, i, default);
        }

        var expected = environment == "Production" ? 1 : 0;
        Assert.Equal(expected, Warnings(nameof(IWebWidgetSettingsStore)));
        Assert.Equal(expected, Warnings(nameof(IWebDashboardLayoutStore)));
        Assert.Equal(expected * 2, host.Context.Log.Entries.Count(e => e.Message.Contains("each node of a cluster keeps its own", StringComparison.Ordinal)));
    }
}
