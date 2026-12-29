using CL.WebLogic.Configuration.Services;
using CL.WebLogic.Security.Pipeline;
using Microsoft.AspNetCore.Http;

namespace CL.WebLogic.Security.Audit;

/// <summary>
/// With <c>Security.Audit.RecordAllRequests</c> on, queues one <c>request</c> entry per request, with the same facts as
/// the other audit entries: method, path (never the query), status, user, tenant, hashed client IP and trace id. No
/// bodies and no headers. Outermost, so the status is the one that was sent.
/// </summary>
public sealed class RequestAuditMiddleware
{
    private readonly RequestDelegate _next;
    private readonly IWebAuditLog _audit;
    private readonly IWebIpHasher _ipHasher;
    private readonly WebLogicConfigHolder _config;
    private readonly TimeProvider _time;

    /// <summary>Creates the middleware.</summary>
    public RequestAuditMiddleware(RequestDelegate next, IWebAuditLog audit, IWebIpHasher ipHasher, WebLogicConfigHolder config, TimeProvider? time = null)
    {
        _next = next ?? throw new ArgumentNullException(nameof(next));
        _audit = audit ?? throw new ArgumentNullException(nameof(audit));
        _ipHasher = ipHasher ?? throw new ArgumentNullException(nameof(ipHasher));
        _config = config ?? throw new ArgumentNullException(nameof(config));
        _time = time ?? TimeProvider.System;
    }

    /// <summary>Runs the request.</summary>
    public async Task InvokeAsync(HttpContext httpContext)
    {
        ArgumentNullException.ThrowIfNull(httpContext);
        var audit = _config.Current.Security.Audit;
        if (!audit.Enabled || !audit.RecordAllRequests)
        {
            await _next(httpContext).ConfigureAwait(false);
            return;
        }

        // Read before anything below rewrites it (/page.md runs as /page).
        var path = httpContext.Request.Path.Value ?? "/";
        var outcome = "failed";
        try
        {
            await _next(httpContext).ConfigureAwait(false);
            outcome = "completed";
        }
        finally
        {
            Record(httpContext, path, outcome);
        }
    }

    private void Record(HttpContext httpContext, string path, string outcome)
    {
        if (_audit is WebAuditLog queue && !queue.HasRoomForRequest())
            return;
        var security = WebSecurityContext.Get(httpContext);
        _audit.Record(new WebAuditEntry
        {
            Timestamp = _time.GetUtcNow(),
            Category = "request",
            Outcome = outcome,
            StatusCode = httpContext.Response.StatusCode,
            UserId = security?.Identity.UserId,
            TenantId = security?.TenantId,
            IpHash = security is null ? null : _ipHasher.Hash(security.ClientIp),
            Method = httpContext.Request.Method,
            Path = path,
            TraceId = httpContext.TraceIdentifier
        });
    }
}
