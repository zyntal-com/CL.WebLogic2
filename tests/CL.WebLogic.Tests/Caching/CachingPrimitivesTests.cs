using CL.WebLogic.Caching.Models;
using CL.WebLogic.Caching.Services;
using CL.WebLogic.Configuration.Models;
using CL.WebLogic.Configuration.Services;
using Microsoft.AspNetCore.Http;

namespace CL.WebLogic.Tests.Caching;

public sealed class CachingPrimitivesTests
{
    private static MemoryFragmentCache Cache() => new(new WebLogicConfigHolder(new WebLogicConfig()));

    [Fact]
    public async Task Concurrent_misses_run_the_factory_once()
    {
        using var cache = Cache();
        var calls = 0;
        var gate = new TaskCompletionSource();
        async ValueTask<string> Factory(CancellationToken _)
        {
            Interlocked.Increment(ref calls);
            await gate.Task;
            return "value";
        }

        var tasks = Enumerable.Range(0, 20).Select(_ => cache.GetOrAddAsync("k", Factory, null, CancellationToken.None).AsTask()).ToList();
        gate.SetResult();
        var results = await Task.WhenAll(tasks);

        Assert.Equal(1, calls);
        Assert.All(results, r => Assert.Equal("value", r));
        Assert.Equal("value", await cache.GetOrAddAsync<string>("k", _ => throw new InvalidOperationException("cached"), null, CancellationToken.None));
    }

    [Fact]
    public async Task Failures_are_not_cached()
    {
        using var cache = Cache();
        await Assert.ThrowsAsync<InvalidOperationException>(() => cache.GetOrAddAsync<int>("k", _ => throw new InvalidOperationException(), null, CancellationToken.None).AsTask());
        Assert.Equal(7, await cache.GetOrAddAsync("k", _ => ValueTask.FromResult(7), null, CancellationToken.None));
    }

    [Fact]
    public async Task Tags_evict_their_entries()
    {
        using var cache = Cache();
        await cache.GetOrAddAsync("post:1", _ => ValueTask.FromResult("a"), new WebFragmentCacheOptions { Tags = ["posts", "post:1"] }, CancellationToken.None);
        await cache.GetOrAddAsync("post:2", _ => ValueTask.FromResult("b"), new WebFragmentCacheOptions { Tags = ["posts"] }, CancellationToken.None);
        await cache.GetOrAddAsync("menu", _ => ValueTask.FromResult("c"), new WebFragmentCacheOptions { Tags = ["menu"] }, CancellationToken.None);

        Assert.Equal(2, cache.EvictTags(["posts"]));
        Assert.Equal("new", await cache.GetOrAddAsync("post:1", _ => ValueTask.FromResult("new"), null, CancellationToken.None));
        Assert.Equal("c", await cache.GetOrAddAsync("menu", _ => ValueTask.FromResult("other"), null, CancellationToken.None));
    }

    [Fact]
    public void Output_cache_refuses_personal_or_stateful_responses()
    {
        static DefaultHttpContext Http(Action<HttpResponse>? configure = null)
        {
            var http = new DefaultHttpContext();
            http.Response.StatusCode = 200;
            configure?.Invoke(http.Response);
            return http;
        }

        Assert.True(WebLogicOutputCachePolicy.IsStorable(Http()));
        Assert.False(WebLogicOutputCachePolicy.IsStorable(Http(r => r.StatusCode = 404)));
        Assert.False(WebLogicOutputCachePolicy.IsStorable(Http(r => r.Headers.SetCookie = "a=b")));
        Assert.False(WebLogicOutputCachePolicy.IsStorable(Http(r => r.Headers.CacheControl = "private")));
        Assert.False(WebLogicOutputCachePolicy.IsStorable(Http(r => r.Headers.CacheControl = "no-store")));
    }

    [Fact]
    public async Task A_stale_fragment_is_served_while_one_background_call_refreshes_it()
    {
        var time = new CL.WebLogic.Testing.Services.ManualTimeProvider();
        using var cache = new MemoryFragmentCache(new WebLogicConfigHolder(new WebLogicConfig()), time);
        var options = new WebFragmentCacheOptions { Duration = TimeSpan.FromMinutes(1), StaleFor = TimeSpan.FromMinutes(10), Tags = ["menu"] };
        var calls = 0;
        var release = new TaskCompletionSource();
        async ValueTask<string> Factory(CancellationToken _)
        {
            var n = Interlocked.Increment(ref calls);
            if (n > 1)
                await release.Task;
            return "v" + n;
        }

        Assert.Equal("v1", await cache.GetOrAddAsync("menu", Factory, options, CancellationToken.None));
        time.Advance(TimeSpan.FromMinutes(2));

        // Stale: every caller gets the old value at once, and only one refresh runs.
        for (var i = 0; i < 5; i++)
            Assert.Equal("v1", await cache.GetOrAddAsync("menu", Factory, options, CancellationToken.None));
        Assert.Equal(2, calls);

        release.SetResult();
        for (var i = 0; i < 50 && await cache.GetOrAddAsync("menu", Factory, options, CancellationToken.None) != "v2"; i++)
            await Task.Delay(10);
        Assert.Equal("v2", await cache.GetOrAddAsync("menu", Factory, options, CancellationToken.None));

        // Evicting the tag drops the value: the next caller waits for a fresh one instead of seeing stale content.
        cache.EvictTags(["menu"]);
        Assert.Equal("v3", await cache.GetOrAddAsync("menu", Factory, options, CancellationToken.None));
    }

    [Fact]
    public async Task A_failed_background_refresh_keeps_the_stale_value()
    {
        var time = new CL.WebLogic.Testing.Services.ManualTimeProvider();
        using var cache = new MemoryFragmentCache(new WebLogicConfigHolder(new WebLogicConfig()), time);
        var options = new WebFragmentCacheOptions { Duration = TimeSpan.FromMinutes(1), StaleFor = TimeSpan.FromMinutes(10) };
        Assert.Equal("ok", await cache.GetOrAddAsync("k", _ => ValueTask.FromResult("ok"), options, CancellationToken.None));
        time.Advance(TimeSpan.FromMinutes(2));

        Assert.Equal("ok", await cache.GetOrAddAsync<string>("k", _ => throw new InvalidOperationException("down"), options, CancellationToken.None));
        Assert.Equal("ok", await cache.GetOrAddAsync<string>("k", _ => ValueTask.FromResult("new"), options, CancellationToken.None));
    }
}
