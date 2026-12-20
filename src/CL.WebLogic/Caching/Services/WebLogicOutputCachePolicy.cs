using CL.WebLogic.Security.Headers;
using CL.WebLogic.Security.Pipeline;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.OutputCaching;

namespace CL.WebLogic.Caching.Services;

/// <summary>
/// Added in front of every WebLogic output-cache policy. Lookups and storage only for anonymous
/// GET/HEAD requests without credentials, a session cookie (a page may show anonymous session
/// data such as a cart) or a waiting flash message; nothing is stored when the response sets cookies,
/// issued a CSRF token, wrote the session, is not 200 or is marked private/no-store. Entries
/// vary by host, tenant, theme (when a selector picked another than the configured one), request culture (when
/// localization is enabled) and whether the WebLogic client asked (JSON vs HTML answers). With
/// <c>Performance.CdnCacheTags</c>, stored responses carry their tags as <c>Cache-Tag</c> and <c>Surrogate-Key</c>;
/// with <c>Performance.StaleWhileRevalidateSeconds</c>, public ones get <c>stale-while-revalidate</c>.
/// </summary>
public sealed class WebLogicOutputCachePolicy : IOutputCachePolicy
{
    /// <summary>Shared instance (stateless).</summary>
    public static WebLogicOutputCachePolicy Instance { get; } = new();

    private static readonly object ServedFromCacheKey = new();

    /// <inheritdoc/>
    public ValueTask CacheRequestAsync(OutputCacheContext context, CancellationToken cancellation)
    {
        ArgumentNullException.ThrowIfNull(context);
        var http = context.HttpContext;
        var config = http.RequestServices?.GetService(typeof(Configuration.Services.WebLogicConfigHolder)) as Configuration.Services.WebLogicConfigHolder;
        var cacheable = IsCacheableRequest(http, config);

        // The stored HTML holds the nonce of the request that rendered it. The output cache keeps the headers as they
        // are when the response starts, which is before the Content-Security-Policy header is written, so the nonce
        // travels in a header of its own: a hit gets it back and answers with the same nonce (see ResponseHardener,
        // which also removes the header again).
        if (cacheable && http.RequestServices?.GetService(typeof(ICspNonceProvider)) is ICspNonceProvider nonces)
            http.Response.Headers[CspNonceProvider.CachedNonceHeader] = nonces.GetNonce(http);

        context.EnableOutputCaching = true;
        context.AllowCacheLookup = cacheable;
        context.AllowCacheStorage = cacheable;
        // No request coalescing: with locking, concurrent misses wait for the first request's render, and when that
        // visitor goes away its cancellation fails every waiter with a 500. A cold page renders a few times instead.
        context.AllowLocking = false;
        ApplyVaryRules(context);

        // The output cache stores the headers as the response starts (ServeResponseAsync runs after that), and the
        // tags are only complete once every policy ran: add the CDN headers when the response starts.
        if (cacheable && config?.Current.Performance is { } performance && (performance.CdnCacheTags || performance.StaleWhileRevalidateSeconds > 0))
            http.Response.OnStarting(static state =>
            {
                var (cache, settings) = ((OutputCacheContext, Configuration.Models.PerformanceConfig))state;
                AddCdnHeaders(cache, settings);
                return Task.CompletedTask;
            }, (context, performance));
        return ValueTask.CompletedTask;
    }

    /// <inheritdoc/>
    public ValueTask ServeFromCacheAsync(OutputCacheContext context, CancellationToken cancellation)
    {
        ArgumentNullException.ThrowIfNull(context);
        context.HttpContext.Items[ServedFromCacheKey] = true;
        // Before the stored headers and body are written: the body goes through the nonce rewriter.
        WebCachedNonceMiddleware.Install(context.HttpContext);
        return ValueTask.CompletedTask;
    }

    /// <inheritdoc/>
    public ValueTask ServeResponseAsync(OutputCacheContext context, CancellationToken cancellation)
    {
        ArgumentNullException.ThrowIfNull(context);
        if (!IsStorable(context.HttpContext))
            context.AllowCacheStorage = false;
        return ValueTask.CompletedTask;
    }

    private static void AddCdnHeaders(OutputCacheContext context, Configuration.Models.PerformanceConfig performance)
    {
        var http = context.HttpContext;
        if (!context.AllowCacheStorage || !IsStorable(http))
            return;
        var headers = http.Response.Headers;
        if (performance.CdnCacheTags && CdnTags(context.Tags) is { Count: > 0 } tags)
        {
            headers["Cache-Tag"] = string.Join(',', tags);
            headers["Surrogate-Key"] = string.Join(' ', tags);
        }
        if (performance.StaleWhileRevalidateSeconds > 0 && headers.CacheControl.ToString() is { Length: > 0 } cacheControl
            && cacheControl.Contains("public", StringComparison.OrdinalIgnoreCase)
            && !cacheControl.Contains("stale-while-revalidate", StringComparison.OrdinalIgnoreCase))
            headers.CacheControl = cacheControl + ", stale-while-revalidate=" + performance.StaleWhileRevalidateSeconds.ToString(System.Globalization.CultureInfo.InvariantCulture);
    }

    // Tags CDNs accept: printable, without the separators the two headers use.
    private static List<string> CdnTags(IEnumerable<string> tags) =>
        [.. tags.Where(t => t.Length is > 0 and <= 128 && t.All(c => c is > ' ' and < (char)127 && c != ','))
            .Distinct(StringComparer.Ordinal).Take(64)];

    /// <summary>True for a GET or HEAD request that carries nothing personal (credentials, session cookie, flash message).</summary>
    internal static bool IsCacheableRequest(HttpContext http, Configuration.Services.WebLogicConfigHolder? config) =>
        (HttpMethods.IsGet(http.Request.Method) || HttpMethods.IsHead(http.Request.Method))
        && !WebResponsePrivacy.IsPersonalRequest(http, config?.Current);

    /// <summary>
    /// What every entry varies by: host, the headers that change the answer (added to any the policy named), tenant,
    /// culture and theme. Applied again after the app's policies (<see cref="WebLogicOutputCacheGuardPolicy"/>).
    /// </summary>
    internal static void ApplyVaryRules(OutputCacheContext context)
    {
        var http = context.HttpContext;
        var rules = context.CacheVaryByRules;
        rules.VaryByHost = true;
        string?[] required = ["X-Requested-With", "Accept", "Origin"];
        var names = rules.HeaderNames;
        var missing = required.Where(h => !names.Any(n => string.Equals(n, h, StringComparison.OrdinalIgnoreCase))).ToArray();
        if (missing.Length > 0)
            rules.HeaderNames = Microsoft.Extensions.Primitives.StringValues.Concat(names, new Microsoft.Extensions.Primitives.StringValues(missing));
        rules.VaryByValues["wl-tenant"] = WebSecurityContext.Get(http)?.TenantId ?? "";
        if (Localization.Models.WebRequestCulture.Get(http) is { } culture)
            rules.VaryByValues["wl-culture"] = culture.Name;
        if (http.RequestServices?.GetService(typeof(Theming.Services.WebActiveTheme)) is Theming.Services.WebActiveTheme theme)
            rules.VaryByValues["wl-theme"] = theme.For(http).Key;
    }

    /// <summary>True when this response comes from the output cache.</summary>
    internal static bool IsServedFromCache(HttpContext http) => http.Items.ContainsKey(ServedFromCacheKey);

    /// <summary>True when the response may be shared with other visitors.</summary>
    public static bool IsStorable(HttpContext http)
    {
        ArgumentNullException.ThrowIfNull(http);
        return http.Response.StatusCode == StatusCodes.Status200OK && !WebResponsePrivacy.IsPersonalResponse(http);
    }
}
