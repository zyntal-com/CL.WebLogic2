using System.Buffers.Text;
using System.Security.Cryptography;
using Microsoft.AspNetCore.Http;

namespace CL.WebLogic.Security.Headers;

/// <summary>Generates a 128-bit random nonce per request and stores it in <c>HttpContext.Items</c>.</summary>
public sealed class CspNonceProvider : ICspNonceProvider
{
    private static readonly object ItemKey = new();
    private static readonly object SwapKey = new();
    private static readonly object RewriterKey = new();

    /// <inheritdoc/>
    public string GetNonce(HttpContext httpContext)
    {
        ArgumentNullException.ThrowIfNull(httpContext);
        if (httpContext.Items.TryGetValue(ItemKey, out var existing) && existing is string nonce)
            return nonce;

        nonce = Base64Url.EncodeToString(RandomNumberGenerator.GetBytes(16)); // URL-safe: no characters to encode in HTML or headers
        httpContext.Items[ItemKey] = nonce;
        return nonce;
    }

    /// <summary>
    /// Internal response header that carries a page's nonce into the output cache. Response hardening removes it
    /// before the response leaves, so clients never see it.
    /// </summary>
    internal const string CachedNonceHeader = "X-WebLogic-Cached-Nonce";

    /// <summary>
    /// Makes <paramref name="nonce"/> this request's nonce: a page served from the output cache keeps the nonce in
    /// its HTML, so the Content-Security-Policy header has to name that one. Ignored when it is not a nonce.
    /// </summary>
    internal static void Adopt(HttpContext httpContext, string? nonce)
    {
        if (nonce is { Length: > 0 and <= 128 } && Base64Url.IsValid(nonce))
            httpContext.Items[ItemKey] = nonce;
    }

    /// <summary>A cached page's nonce (<paramref name="Old"/>) and the one this response uses in its place.</summary>
    internal sealed record NonceSwap(string Old, string New);

    /// <summary>Marks that the output cache's body rewriter runs for this request (see <c>WebCachedNonceMiddleware</c>).</summary>
    internal static void RewriterInstalled(HttpContext httpContext) => httpContext.Items[RewriterKey] = true;

    /// <summary>Whether <see cref="RewriterInstalled"/> was called for this request.</summary>
    internal static bool HasRewriter(HttpContext httpContext) => httpContext.Items.ContainsKey(RewriterKey);

    /// <summary>
    /// For a page served from the output cache: a fresh nonce for this response in place of the one stored in the
    /// page, so visitors do not all share it. Decided once per request; both the Content-Security-Policy header and
    /// the body rewriter ask. Without the rewriter (or when the nonces differ in length) the stored nonce is kept,
    /// as before, and null is returned.
    /// </summary>
    internal static NonceSwap? SwapForCachedPage(HttpContext httpContext, ICspNonceProvider nonces)
    {
        if (httpContext.Items.TryGetValue(SwapKey, out var decided))
            return decided as NonceSwap;
        NonceSwap? swap = null;
        if (httpContext.Response.Headers.TryGetValue(CachedNonceHeader, out var value)
            && value.ToString() is { Length: > 0 and <= 128 } old && Base64Url.IsValid(old))
        {
            var fresh = HasRewriter(httpContext) ? nonces.GetNonce(httpContext) : null;
            if (fresh is not null && fresh.Length == old.Length && !string.Equals(fresh, old, StringComparison.Ordinal) && Base64Url.IsValid(fresh))
                swap = new NonceSwap(old, fresh);
            else
                Adopt(httpContext, old);
        }
        httpContext.Items[SwapKey] = swap;
        return swap;
    }

    /// <summary>The nonce when one was issued for this request, else null (used by response hardening).</summary>
    public static string? Peek(HttpContext httpContext) =>
        httpContext.Items.TryGetValue(ItemKey, out var existing) ? existing as string : null;
}
