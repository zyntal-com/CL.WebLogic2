using System.Net;
using CL.WebLogic.Configuration.Models;
using CL.WebLogic.Results;
using CL.WebLogic.Routing.Services;
using CL.WebLogic.Testing.Services;

namespace CL.WebLogic.IntegrationTests.Theming;

public sealed class ErrorPageWaitTests
{
    [Fact]
    public async Task The_429_page_is_told_the_Retry_After_seconds()
    {
        var config = new WebLogicConfig();
        config.Security.RateLimits.Policies.Add(new RateLimitPolicyConfig { Name = "tiny", Permits = 1, WindowSeconds = 3600 });
        await using var host = await WebLogicTestHost.StartAsync(new WebLogicTestHostOptions
        {
            Config = config,
            ConfigureWebLogic = web => web.AddContributor(new DelegateContributor(b =>
                b.MapPage("/page", (_, _) => ValueTask.FromResult<WebResult>(WebResult.Text("ok"))).AllowAnonymous().WithRateLimit("tiny")))
        });
        host.WriteContentFile("theme/errors/error.html", "<p>{model:status_code}: {if:model:wait}wait {model:wait}{else}no wait{/if}</p>");

        await host.Client.GetAsync("/page");
        var limited = await host.Client.GetAsync("/page");
        var missing = await host.Client.GetAsync("/nope");

        Assert.Equal(HttpStatusCode.TooManyRequests, limited.StatusCode);
        var seconds = (int)limited.Headers.RetryAfter!.Delta!.Value.TotalSeconds;
        Assert.True(seconds > 0);
        Assert.Equal($"<p>429: wait {seconds}</p>", await limited.Content.ReadAsStringAsync());
        Assert.Equal("<p>404: no wait</p>", await missing.Content.ReadAsStringAsync());
    }
}
