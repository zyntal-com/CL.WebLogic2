using CL.WebLogic.Security.Audit;
using CL.WebLogic.Security.Sessions;
using CL.WebLogic.Testing.Services;

namespace CL.WebLogic.Tests.Security;

/// <summary>
/// Security audit M9: a timeout (TaskCanceledException) in a sink or store escaped ExecuteAsync, and with the
/// default BackgroundServiceExceptionBehavior.StopHost that stopped the whole host.
/// </summary>
public sealed class BackgroundServiceFailureTests
{
    private sealed class TimingOutSink : IWebAuditSink
    {
        public List<string> Written { get; } = [];
        public int Calls;

        public ValueTask WriteAsync(IReadOnlyList<WebAuditEntry> entries, CancellationToken cancellationToken)
        {
            if (Interlocked.Increment(ref Calls) == 1)
                throw new TaskCanceledException("The request was canceled due to the configured HttpClient.Timeout");
            lock (Written)
                Written.AddRange(entries.Select(e => e.Category));
            return ValueTask.CompletedTask;
        }
    }

    private sealed class TimingOutSessionStore : IWebSessionStore
    {
        public int Sweeps;

        public Task<int> DeleteExpiredAsync(DateTimeOffset now, CancellationToken cancellationToken) =>
            Interlocked.Increment(ref Sweeps) == 1 ? throw new TaskCanceledException("database timeout") : Task.FromResult(0);

        public Task<WebSessionRecord?> GetAsync(string idHash, CancellationToken cancellationToken) => Task.FromResult<WebSessionRecord?>(null);
        public Task SaveAsync(WebSessionRecord record, CancellationToken cancellationToken) => Task.CompletedTask;
        public Task DeleteAsync(string idHash, CancellationToken cancellationToken) => Task.CompletedTask;
        public Task<int> DeleteForUserAsync(string userId, CancellationToken cancellationToken) => Task.FromResult(0);
    }

    private static WebAuditEntry Entry(string category) => new() { Timestamp = DateTimeOffset.UtcNow, Category = category, Outcome = "ok" };

    [Fact]
    public async Task Regression_A_sink_timeout_does_not_end_the_audit_flush()
    {
        using var context = new FakeWebLogicContext();
        var log = new WebAuditLog(context.Config, new HmacIpHasher(context.Config, context));
        var sink = new TimingOutSink();
        using var service = new AuditFlushService(log, sink, context);
        await service.StartAsync(CancellationToken.None);

        log.Record(Entry("first"));
        await WaitAsync(() => Volatile.Read(ref sink.Calls) >= 1);
        log.Record(Entry("second"));
        await WaitAsync(() => { lock (sink.Written) return sink.Written.Contains("second"); });

        Assert.False(service.ExecuteTask!.IsCompleted);
        await service.StopAsync(CancellationToken.None);
    }

    [Fact]
    public async Task Regression_A_store_timeout_does_not_end_the_session_sweeper()
    {
        using var context = new FakeWebLogicContext();
        var clock = new ManualTimeProvider();
        var store = new TimingOutSessionStore();
        using var service = new SessionSweeperService(store, context, clock);
        await service.StartAsync(CancellationToken.None);

        await WaitAsync(() => clock.PendingTimers > 0);
        clock.Advance(TimeSpan.FromMinutes(5));
        await WaitAsync(() => Volatile.Read(ref store.Sweeps) >= 1);
        await WaitAsync(() => clock.PendingTimers > 0 || service.ExecuteTask!.IsCompleted);
        Assert.False(service.ExecuteTask!.IsCompleted);
        clock.Advance(TimeSpan.FromMinutes(5));
        await WaitAsync(() => Volatile.Read(ref store.Sweeps) >= 2);

        Assert.False(service.ExecuteTask!.IsCompleted);
        await service.StopAsync(CancellationToken.None);
    }

    private static async Task WaitAsync(Func<bool> condition)
    {
        for (var i = 0; i < 300 && !condition(); i++)
            await Task.Delay(10);
        Assert.True(condition());
    }
}
