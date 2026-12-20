using CL.WebLogic.Caching.Services;
using CL.WebLogic.Hosting.Services;
using CL.WebLogic.IntegrationTests.Security;
using CL.WebLogic.Results;
using CL.WebLogic.Routing.Services;
using CL.WebLogic.Security.Antiforgery;
using CL.WebLogic.Testing.Services;
using Microsoft.Extensions.DependencyInjection;

namespace CL.WebLogic.IntegrationTests.Caching;

public sealed class CachingTests
{
    private sealed class Counter
    {
        private int _value;

        public int Next() => Interlocked.Increment(ref _value);
    }

    private static Task<WebLogicTestHost> StartAsync(Counter counter) =>
        SecurityTestSite.StartAsync(web: web =>
        {
            web.AddOutputCachePolicy("posts", p => p.Tag("posts").Expire(TimeSpan.FromMinutes(5)));
            web.AddContributor(new DelegateContributor(b =>
            {
                b.MapPage("/cached", (_, _) => ValueTask.FromResult<WebResult>(WebResult.Text("n=" + counter.Next()))).AllowAnonymous().WithOutputCache("default");
                b.MapPage("/tagged", (_, _) => ValueTask.FromResult<WebResult>(WebResult.Text("n=" + counter.Next()))).AllowAnonymous().WithOutputCache("posts");
                b.MapApi("/write", (_, _) => ValueTask.FromResult<WebResult>(WebResult.Text("ok")), "POST").AllowAnonymous().AllowCrossSitePost().EvictsCacheTags("posts");
                b.MapApi("/write-refused", (_, _) => ValueTask.FromResult<WebResult>(WebResult.Status(400)), "POST").AllowAnonymous().AllowCrossSitePost().EvictsCacheTags("posts");
                b.MapApi("/write-read", (_, _) => ValueTask.FromResult<WebResult>(WebResult.Text("ok"))).AllowAnonymous().EvictsCacheTags("posts");
                b.MapPage("/with-form", (r, _) =>
                {
                    r.GetRequiredService<IWebCsrfTokens>().GetToken(r.HttpContext);
                    return ValueTask.FromResult<WebResult>(WebResult.Text("n=" + counter.Next()));
                }).AllowAnonymous().WithOutputCache("default");
                b.MapPage("/nonced", (r, _) => ValueTask.FromResult<WebResult>(WebResult.Text(
                    "nonce=" + r.GetRequiredService<CL.WebLogic.Security.Headers.ICspNonceProvider>().GetNonce(r.HttpContext) + ";n=" + counter.Next()))).AllowAnonymous().WithOutputCache("default");
                b.MapPage("/fragment", async (r, ct) =>
                    WebResult.Text(await r.Cache.GetOrAddAsync("menu", _ => ValueTask.FromResult("n=" + counter.Next()), tags: ["menu"], cancellationToken: ct))).AllowAnonymous();
            }), new Routing.Models.WebContributorDescriptor { Id = "tests.cache", Name = "Cache" });
        });

    [Fact]
    public async Task Anonymous_pages_are_served_from_the_output_cache()
    {
        var counter = new Counter();
        await using var host = await StartAsync(counter);

        Assert.Equal("n=1", await host.Client.GetStringAsync("/cached"));
        Assert.Equal("n=1", await host.CreateClient().GetStringAsync("/cached"));
    }

    [Fact]
    public async Task A_cached_page_gets_a_fresh_nonce_in_its_html_and_its_policy_on_every_hit()
    {
        // Seen in production: the cached HTML kept the first request's nonce while every hit got a new one in the
        // Content-Security-Policy header, so the browser blocked every script on the page.
        // Security audit MED-01: replaying the stored nonce instead gave every visitor the same one.
        var counter = new Counter();
        await using var host = await StartAsync(counter);

        var seen = new HashSet<string>(StringComparer.Ordinal);
        for (var i = 0; i < 3; i++)
        {
            using var response = await host.CreateClient().GetAsync("/nonced");
            var body = await response.Content.ReadAsStringAsync();
            Assert.EndsWith(";n=1", body);
            var nonce = body[6..body.IndexOf(';', StringComparison.Ordinal)];
            Assert.Contains("'nonce-" + nonce + "'", response.Headers.GetValues("Content-Security-Policy").Single());
            Assert.False(response.Headers.Contains("X-WebLogic-Cached-Nonce"));
            Assert.True(seen.Add(nonce), "the same nonce was served twice");
        }

        // A page that is not served from the cache still gets a nonce of its own.
        using var first = await host.CreateClient().GetAsync("/nonced?a=1");
        using var second = await host.CreateClient().GetAsync("/fragment");
        Assert.NotEqual(first.Headers.GetValues("Content-Security-Policy").Single(), second.Headers.GetValues("Content-Security-Policy").Single());
    }

    [Fact]
    public async Task Signed_in_requests_and_csrf_pages_are_never_cached()
    {
        var counter = new Counter();
        await using var host = await StartAsync(counter);
        await host.Client.GetAsync("/signin?user=u1");

        Assert.Equal("n=1", await host.Client.GetStringAsync("/cached"));
        Assert.Equal("n=2", await host.Client.GetStringAsync("/cached"));
        var anonymous = host.CreateClient();
        Assert.Equal("n=3", await anonymous.GetStringAsync("/cached")); // the signed-in answer was not stored

        Assert.Equal("n=4", await anonymous.GetStringAsync("/with-form"));
        Assert.Equal("n=5", await anonymous.GetStringAsync("/with-form")); // a page that issued a CSRF token is personal
    }

    [Fact]
    public async Task Visitors_with_an_anonymous_session_bypass_the_output_cache()
    {
        // Security review: a page reading anonymous session data (cart, preferences) could be
        // stored for one visitor and served to everyone else.
        var counter = new Counter();
        await using var host = await StartAsync(counter);
        Assert.Equal("n=1", await host.Client.GetStringAsync("/cached"));

        var shopper = host.CreateClient();
        await shopper.GetAsync("/session/set?v=cart");
        Assert.Equal("n=2", await shopper.GetStringAsync("/cached"));
        Assert.Equal("n=1", await host.CreateClient().GetStringAsync("/cached")); // the shared entry is untouched
    }

    [Fact]
    public async Task A_successful_write_route_evicts_its_tags()
    {
        var counter = new Counter();
        await using var host = await StartAsync(counter);

        Assert.Equal("n=1", await host.Client.GetStringAsync("/tagged"));
        await host.Client.PostAsync("/write-refused", null);   // refused: nothing changed
        await host.Client.GetAsync("/write-read");               // a GET never evicts
        Assert.Equal("n=1", await host.Client.GetStringAsync("/tagged"));

        Assert.True((await host.Client.PostAsync("/write", null)).IsSuccessStatusCode);
        Assert.Equal("n=2", await host.Client.GetStringAsync("/tagged"));
    }

    [Fact]
    public async Task Tags_evict_pages_and_fragments()
    {
        var counter = new Counter();
        await using var host = await StartAsync(counter);
        var invalidator = host.Services.GetRequiredService<IWebCacheInvalidator>();

        Assert.Equal("n=1", await host.Client.GetStringAsync("/tagged"));
        Assert.Equal("n=1", await host.Client.GetStringAsync("/tagged"));
        Assert.Equal("n=2", await host.Client.GetStringAsync("/fragment"));
        Assert.Equal("n=2", await host.Client.GetStringAsync("/fragment"));

        await invalidator.EvictTagsAsync(["posts", "menu"], CancellationToken.None);

        Assert.Equal("n=3", await host.Client.GetStringAsync("/tagged"));
        Assert.Equal("n=4", await host.Client.GetStringAsync("/fragment"));
    }
}
