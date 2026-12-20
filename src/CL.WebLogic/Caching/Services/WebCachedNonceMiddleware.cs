using CL.WebLogic.Security.Headers;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Http.Features;

namespace CL.WebLogic.Caching.Services;

/// <summary>
/// Gives each page served from the output cache a nonce of its own. The stored HTML holds the nonce of the request
/// that rendered it; on a cache hit this rewrites it to the response's fresh nonce (same length, so
/// <c>Content-Length</c> holds) and the Content-Security-Policy names the fresh one. Without it every visitor would
/// see the same nonce for as long as the page stays cached.
/// </summary>
/// <remarks>Sits directly in front of the output cache, inside compression and ETags.</remarks>
internal sealed class WebCachedNonceMiddleware
{
    private static readonly object InstalledKey = new();
    private readonly RequestDelegate _next;

    /// <summary>Creates the middleware.</summary>
    public WebCachedNonceMiddleware(RequestDelegate next) => _next = next ?? throw new ArgumentNullException(nameof(next));

    /// <summary>Runs the request.</summary>
    public async Task InvokeAsync(HttpContext context)
    {
        CspNonceProvider.RewriterInstalled(context);
        try
        {
            await _next(context).ConfigureAwait(false);
            // Only a cache hit installed the rewriter: other responses are left exactly as they were.
            if (context.Items.TryGetValue(InstalledKey, out var value) && value is Installed installed)
            {
                await installed.Feature.CompleteAsync().ConfigureAwait(false);
                await installed.Stream.FinishAsync(context.RequestAborted).ConfigureAwait(false);
            }
        }
        finally
        {
            if (context.Items.TryGetValue(InstalledKey, out var value) && value is Installed installed)
            {
                context.Features.Set(installed.Original);
                await installed.Stream.DisposeAsync().ConfigureAwait(false);
            }
        }
    }

    /// <summary>
    /// Called by the output cache policy on a hit, before the stored response is written: routes the body through
    /// the rewriter. Does nothing when this middleware is not in the pipeline or no nonce provider is registered.
    /// </summary>
    internal static void Install(HttpContext context)
    {
        if (!CspNonceProvider.HasRewriter(context) || context.Items.ContainsKey(InstalledKey)
            || context.RequestServices?.GetService(typeof(ICspNonceProvider)) is not ICspNonceProvider nonces)
            return;
        var original = context.Features.Get<IHttpResponseBodyFeature>()!;
        var stream = new NonceRewriteStream(original.Stream, () => CspNonceProvider.SwapForCachedPage(context, nonces));
        var feature = new StreamResponseBodyFeature(stream, original);
        context.Features.Set<IHttpResponseBodyFeature>(feature);
        context.Items[InstalledKey] = new Installed(original, feature, stream);
    }

    private sealed record Installed(IHttpResponseBodyFeature Original, StreamResponseBodyFeature Feature, NonceRewriteStream Stream);
}
