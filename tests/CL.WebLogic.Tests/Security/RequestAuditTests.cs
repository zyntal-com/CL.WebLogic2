using CL.WebLogic.Configuration.Models;
using CL.WebLogic.Configuration.Services;
using CL.WebLogic.Security.Audit;
using Microsoft.AspNetCore.Http;

namespace CL.WebLogic.Tests.Security;

public sealed class RequestAuditTests
{
    private sealed class NoHash : IWebIpHasher
    {
        public string? Hash(System.Net.IPAddress? address) => null;
    }

    [Fact]
    public async Task Request_entries_only_use_half_the_queue_and_never_push_security_events_out()
    {
        var config = new WebLogicConfigHolder(new WebLogicConfig
        {
            Security = new SecurityConfig { Audit = new AuditConfig { RecordAllRequests = true, QueueCapacity = 100 } }
        });
        var log = new WebAuditLog(config, new NoHash());
        var middleware = new RequestAuditMiddleware(_ => Task.CompletedTask, log, new NoHash(), config);

        for (var i = 0; i < 80; i++)
            await middleware.InvokeAsync(new DefaultHttpContext());

        Assert.Equal(50, log.QueueLength);
        Assert.Equal(30, log.Dropped);
        for (var i = 0; i < 50; i++)
            log.Record(new WebAuditEntry { Timestamp = DateTimeOffset.UtcNow, Category = "auth.signin", Outcome = "success" });
        Assert.Equal(100, log.QueueLength);
        Assert.Equal(30, log.Dropped);
    }
}
