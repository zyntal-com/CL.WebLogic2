using CL.WebLogic.Caching.Models;
using CL.WebLogic.Caching.Services;
using CL.WebLogic.Testing.Services;
using CodeLogic.Core.Logging;

namespace CL.WebLogic.Tests.Caching;

/// <summary>Security audit L28: factories that outlive the request that started them.</summary>
public sealed class FragmentCacheFailureTests
{
    [Fact]
    public async Task Regression_A_waiter_is_not_failed_by_the_first_callers_cancelled_factory()
    {
        using var context = new FakeWebLogicContext();
        using var cache = new MemoryFragmentCache(context.Config, TimeProvider.System, context);
        using var firstRequest = new CancellationTokenSource();
        var started = new TaskCompletionSource();

        // The first caller's factory captured its own request's token (the mistake the docs warn about).
        var first = cache.GetOrAddAsync("k", async _ =>
        {
            started.SetResult();
            await Task.Delay(Timeout.Infinite, firstRequest.Token);
            return "first";
        }, null, firstRequest.Token).AsTask();
        await started.Task;
        var second = cache.GetOrAddAsync("k", _ => ValueTask.FromResult("second"), null, CancellationToken.None).AsTask();

        await firstRequest.CancelAsync();

        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => first);
        Assert.Equal("second", await second);
        Assert.Equal("second", await cache.GetOrAddAsync<string>("k", _ => throw new InvalidOperationException("cached"), null, CancellationToken.None));
    }

    [Fact]
    public async Task Regression_A_failed_background_refresh_is_logged()
    {
        using var context = new FakeWebLogicContext();
        var time = new ManualTimeProvider();
        using var cache = new MemoryFragmentCache(context.Config, time, context);
        var options = new WebFragmentCacheOptions { Duration = TimeSpan.FromMinutes(1), StaleFor = TimeSpan.FromMinutes(10) };
        Assert.Equal("v1", await cache.GetOrAddAsync("menu", _ => ValueTask.FromResult("v1"), options, CancellationToken.None));
        time.Advance(TimeSpan.FromMinutes(2));

        // The refresh runs after the request that triggered it ended: its scoped services are gone.
        Assert.Equal("v1", await cache.GetOrAddAsync<string>("menu", _ => throw new ObjectDisposedException("DbContext"), options, CancellationToken.None));

        for (var i = 0; i < 100 && !context.Log.Contains(LogLevel.Warning, "refreshing 'menu'"); i++)
            await Task.Delay(10);
        Assert.True(context.Log.Contains(LogLevel.Warning, "refreshing 'menu'"));
    }
}
