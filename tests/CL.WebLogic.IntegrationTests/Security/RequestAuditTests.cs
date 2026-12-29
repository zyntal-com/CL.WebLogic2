using System.Collections.Concurrent;
using System.Net;
using CL.WebLogic.Security.Audit;
using CL.WebLogic.Testing.Services;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;

namespace CL.WebLogic.IntegrationTests.Security;

public sealed class RequestAuditTests
{
    [Fact]
    public async Task RecordAllRequests_adds_one_entry_per_request_without_query_or_address()
    {
        var sink = new CollectingSink();
        await using var host = await StartAsync(sink, recordAll: true);

        await host.Client.GetAsync("/signin?user=alice");
        await host.Client.GetAsync("/public?secret=s3cret");
        await host.Client.GetAsync("/secure?secret=s3cret");
        await host.Client.PostAsync("/submit", new StringContent("{\"secret\":\"s3cret\"}"));

        var requests = await sink.WaitForRequestsAsync(4);
        var page = Assert.Single(requests, e => e.Path == "/public");
        Assert.Equal(("completed", 200, "GET", "alice"), (page.Outcome, page.StatusCode, page.Method, page.UserId));
        Assert.Equal(64, page.IpHash?.Length);
        Assert.NotEmpty(page.TraceId);
        Assert.Equal(403, Assert.Single(requests, e => e.Path == "/submit").StatusCode); // rejected requests count too
        Assert.DoesNotContain("s3cret", System.Text.Json.JsonSerializer.Serialize(sink.Entries));
    }

    [Fact]
    public async Task RecordAllRequests_is_off_by_default()
    {
        var sink = new CollectingSink();
        await using var host = await StartAsync(sink, recordAll: false);

        await host.Client.GetAsync("/public");
        Assert.Equal(HttpStatusCode.Forbidden, (await host.Client.PostAsync("/submit", new StringContent("{}"))).StatusCode);

        // The rejection is queued after the first request, so once it arrives nothing earlier is still waiting.
        await sink.WaitAsync(e => e.Category == "security.antiforgery");
        Assert.DoesNotContain(sink.Entries, e => e.Category == "request");
    }

    private static Task<WebLogicTestHost> StartAsync(CollectingSink sink, bool recordAll) =>
        SecurityTestSite.StartAsync(c => c.Security.Audit.RecordAllRequests = recordAll,
            web => web.Services.Replace(ServiceDescriptor.Singleton<IWebAuditSink>(sink)));

    private sealed class CollectingSink : IWebAuditSink
    {
        private readonly ConcurrentQueue<WebAuditEntry> _entries = new();

        public IReadOnlyList<WebAuditEntry> Entries => [.. _entries];

        public ValueTask WriteAsync(IReadOnlyList<WebAuditEntry> entries, CancellationToken cancellationToken)
        {
            foreach (var entry in entries)
                _entries.Enqueue(entry);
            return ValueTask.CompletedTask;
        }

        public async Task<IReadOnlyList<WebAuditEntry>> WaitForRequestsAsync(int count)
        {
            await WaitAsync(_ => _entries.Count(e => e.Category == "request") >= count);
            return [.. _entries.Where(e => e.Category == "request")];
        }

        public async Task WaitAsync(Func<WebAuditEntry, bool> predicate)
        {
            for (var i = 0; i < 200 && !_entries.Any(predicate); i++)
                await Task.Delay(50);
            Assert.Contains(_entries, e => predicate(e));
        }
    }
}
