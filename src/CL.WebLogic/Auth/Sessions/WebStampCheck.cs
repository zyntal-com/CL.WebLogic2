using Microsoft.AspNetCore.Http;

namespace CL.WebLogic.Auth.Sessions;

/// <summary>
/// Remembers, for one request, that the session's security stamp was checked against the user store
/// and matched. A later stamp change in the same request was then made by this session (enabling
/// two-factor, removing a passkey), and <c>RefreshAsync</c> may carry the session over to the new
/// stamp; a stamp changed anywhere else ends the session instead.
/// </summary>
internal static class WebStampCheck
{
    private static readonly object Key = new();

    /// <summary>Records that <paramref name="stamp"/> was the user's current stamp during this request.</summary>
    public static void Verified(HttpContext httpContext, string? stamp)
    {
        if (stamp is not null)
            httpContext.Items[Key] = stamp;
    }

    /// <summary>True when <paramref name="stamp"/> was confirmed current earlier in this request.</summary>
    public static bool WasVerified(HttpContext httpContext, string? stamp) =>
        stamp is not null && httpContext.Items.TryGetValue(Key, out var value) && value is string verified
        && string.Equals(verified, stamp, StringComparison.Ordinal);
}
