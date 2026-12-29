using CL.WebLogic.Caching.Services;
using CL.WebLogic.Configuration.Services;
using CL.WebLogic.Localization.Services;
using CL.WebLogic.Realtime.Services;
using CL.WebLogic.Security.Audit;
using CL.WebLogic.Security.Pipeline;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.ResponseCompression;

namespace CL.WebLogic.Hosting.Services;

/// <summary>Adds WebLogic's middleware to the request pipeline.</summary>
public static class WebLogicApplicationBuilderExtensions
{
    /// <summary>
    /// Adds, in order: the request audit (off by default), the exception boundary, the realtime request broadcaster, WebSockets, the
    /// pre-routing security stages (network, host, transport, throttling, authentication), routing,
    /// CORS, the request culture (when localization is enabled), the endpoint security stages
    /// (limits, route throttling, authorization, CSRF), ASP.NET authorization for minimal APIs,
    /// response compression and page ETags (both off by default) and the output cache. Call before
    /// <c>MapCodeLogicWebLogic()</c>.
    /// </summary>
    public static IApplicationBuilder UseCodeLogicWebLogic(this IApplicationBuilder app)
    {
        ArgumentNullException.ThrowIfNull(app);

        var config = app.ApplicationServices.GetRequiredService<WebLogicConfigHolder>().Current;
        // Pass-through unless Security.Audit.RecordAllRequests is on. Outside the boundary, to see the final status.
        app.UseMiddleware<RequestAuditMiddleware>();
        app.UseMiddleware<ExceptionBoundaryMiddleware>();
        // Outermost after the boundary: /page.md runs /page through everything below and converts the HTML.
        app.UseMiddleware<Seo.Services.WebMarkdownMiddleware>();
        app.UseMiddleware<RealtimeRequestBroadcastMiddleware>();
        app.UseWebSockets(new WebSocketOptions { KeepAliveInterval = TimeSpan.FromSeconds(config.Realtime.HeartbeatSeconds) });
        app.UseMiddleware<WebSecurityMiddleware>();
        app.UseRouting();
        app.UseCors();
        // Before endpoint security and the output cache: both see the request culture.
        app.UseMiddleware<WebCultureMiddleware>();
        app.UseMiddleware<WebEndpointSecurityMiddleware>();
        app.UseAuthorization();
        // Pass-throughs unless Compression.Enabled / ETags are on (read per request). Outside the
        // output cache, so cached entries stay uncompressed and still get ETags.
        app.UseMiddleware<ResponseCompressionMiddleware>(app.ApplicationServices.GetRequiredService<WebCompressionProvider>());
        app.UseMiddleware<WebETagMiddleware>();
        // After endpoint security, so a cache hit can never skip authorization.
        if (config.Cache.OutputCache)
        {
            // A cached page gets a fresh CSP nonce per response instead of the one it was rendered with.
            app.UseMiddleware<Caching.Services.WebCachedNonceMiddleware>();
            app.UseOutputCache();
        }
        return app;
    }
}
