using Microsoft.AspNetCore.OutputCaching;

namespace CL.WebLogic.Caching.Services;

/// <summary>
/// Added after the app's part of every WebLogic output-cache policy, so nothing the app configures can undo
/// <see cref="WebLogicOutputCachePolicy"/>'s rules: a personal request is never looked up or stored, a personal or
/// non-200 response is never stored, and entries always vary by host, the answer-changing headers, tenant, culture
/// and theme. (<c>SetVaryByHost(false)</c>, a replaced header list or a policy that turns storage back on would
/// otherwise share one visitor's page with another.)
/// </summary>
internal sealed class WebLogicOutputCacheGuardPolicy : IOutputCachePolicy
{
    /// <inheritdoc/>
    public ValueTask CacheRequestAsync(OutputCacheContext context, CancellationToken cancellation)
    {
        ArgumentNullException.ThrowIfNull(context);
        var http = context.HttpContext;
        var config = http.RequestServices?.GetService(typeof(Configuration.Services.WebLogicConfigHolder)) as Configuration.Services.WebLogicConfigHolder;
        if (!WebLogicOutputCachePolicy.IsCacheableRequest(http, config))
        {
            context.AllowCacheLookup = false;
            context.AllowCacheStorage = false;
        }
        WebLogicOutputCachePolicy.ApplyVaryRules(context);
        return ValueTask.CompletedTask;
    }

    /// <inheritdoc/>
    public ValueTask ServeFromCacheAsync(OutputCacheContext context, CancellationToken cancellation) => ValueTask.CompletedTask;

    /// <inheritdoc/>
    public ValueTask ServeResponseAsync(OutputCacheContext context, CancellationToken cancellation)
    {
        ArgumentNullException.ThrowIfNull(context);
        if (!WebLogicOutputCachePolicy.IsStorable(context.HttpContext))
            context.AllowCacheStorage = false;
        return ValueTask.CompletedTask;
    }
}
