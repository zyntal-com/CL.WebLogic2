using CL.WebLogic.Hosting.Services;
using CL.WebLogic.IntegrationTests.Security;
using CL.WebLogic.Results;
using CL.WebLogic.Routing.Services;
using CL.WebLogic.Security.Antiforgery;
using CL.WebLogic.Testing.Services;
using Microsoft.AspNetCore.OutputCaching;

namespace CL.WebLogic.IntegrationTests.Caching;

/// <summary>Security audit MED-05/06 and L27: an app's policy cannot undo WebLogic's output-cache rules.</summary>
public sealed class OutputCacheGuardTests
{
    private sealed class Counter
    {
        private int _value;

        public int Next() => Interlocked.Increment(ref _value);
    }

    // What a careless (or third-party) policy might do: cache everything, whoever asks.
    private sealed class CacheEverything : IOutputCachePolicy
    {
        public ValueTask CacheRequestAsync(OutputCacheContext context, CancellationToken cancellation)
        {
            context.EnableOutputCaching = true;
            context.AllowCacheLookup = true;
            context.AllowCacheStorage = true;
            return ValueTask.CompletedTask;
        }

        public ValueTask ServeFromCacheAsync(OutputCacheContext context, CancellationToken cancellation) => ValueTask.CompletedTask;

        public ValueTask ServeResponseAsync(OutputCacheContext context, CancellationToken cancellation)
        {
            context.AllowCacheStorage = true;
            return ValueTask.CompletedTask;
        }
    }

    private static Task<WebLogicTestHost> StartAsync(Counter counter) =>
        SecurityTestSite.StartAsync(web: web =>
        {
            web.AddOutputCachePolicy("loose", p => p.AddPolicy<CacheEverything>().SetVaryByHost(false).SetVaryByHeader("X-Other").Expire(TimeSpan.FromMinutes(5)));
            web.AddContributor(new DelegateContributor(b =>
            {
                b.MapPage("/loose", (r, _) => ValueTask.FromResult<WebResult>(WebResult.Text((r.Identity.UserId ?? "anon") + ";n=" + counter.Next()))).AllowAnonymous().WithOutputCache("loose");
                b.MapPage("/loose-form", (r, _) =>
                {
                    r.GetRequiredService<IWebCsrfTokens>().GetToken(r.HttpContext);
                    return ValueTask.FromResult<WebResult>(WebResult.Text("n=" + counter.Next()));
                }).AllowAnonymous().WithOutputCache("loose");
                b.MapPage("/host", (r, _) => ValueTask.FromResult<WebResult>(WebResult.Text(r.HttpContext.Request.Host.Host + ";n=" + counter.Next()))).AllowAnonymous().WithOutputCache("loose");
                b.MapPage("/echo/{name}", (r, _) => ValueTask.FromResult<WebResult>(WebResult.Text(r.GetRouteValue("name") + ";n=" + counter.Next()))).AllowAnonymous().WithOutputCache("default");
            }), new Routing.Models.WebContributorDescriptor { Id = "tests.cache-guard", Name = "Cache guard" });
        });

    [Fact]
    public async Task Regression_An_app_policy_cannot_store_or_serve_personal_responses()
    {
        var counter = new Counter();
        await using var host = await StartAsync(counter);
        await host.Client.GetAsync("/signin?user=u1");

        Assert.Equal("u1;n=1", await host.Client.GetStringAsync("/loose"));
        Assert.Equal("anon;n=2", await host.CreateClient().GetStringAsync("/loose")); // the signed-in page was not stored
        Assert.Equal("u1;n=3", await host.Client.GetStringAsync("/loose"));           // and the anonymous one is not served to u1

        Assert.Equal("n=4", await host.CreateClient().GetStringAsync("/loose-form"));
        Assert.Equal("n=5", await host.CreateClient().GetStringAsync("/loose-form")); // a CSRF page is personal
    }

    [Fact]
    public async Task Regression_An_app_policy_cannot_stop_entries_varying_by_host_and_headers()
    {
        var counter = new Counter();
        await using var host = await StartAsync(counter);

        Assert.Equal("a.test;n=1", await GetAsync(host, "/host", "a.test"));
        Assert.Equal("b.test;n=2", await GetAsync(host, "/host", "b.test"));
        Assert.Equal("a.test;n=1", await GetAsync(host, "/host", "a.test"));

        // The WebLogic client's JSON answers and the HTML page are different entries.
        using var json = new HttpRequestMessage(HttpMethod.Get, "/host");
        json.Headers.Host = "a.test";
        json.Headers.Add("X-Requested-With", "WebLogic");
        Assert.Equal("a.test;n=3", await (await host.CreateClient().SendAsync(json)).Content.ReadAsStringAsync());
    }

    [Fact]
    public async Task Regression_Cached_paths_are_case_sensitive() // security audit L27
    {
        var counter = new Counter();
        await using var host = await StartAsync(counter);

        Assert.Equal("Ada;n=1", await host.Client.GetStringAsync("/echo/Ada"));
        Assert.Equal("ada;n=2", await host.Client.GetStringAsync("/echo/ada"));
        Assert.Equal("Ada;n=1", await host.Client.GetStringAsync("/echo/Ada"));
    }

    private static async Task<string> GetAsync(WebLogicTestHost host, string path, string hostName)
    {
        using var request = new HttpRequestMessage(HttpMethod.Get, path);
        request.Headers.Host = hostName;
        using var response = await host.CreateClient().SendAsync(request);
        return await response.Content.ReadAsStringAsync();
    }
}
