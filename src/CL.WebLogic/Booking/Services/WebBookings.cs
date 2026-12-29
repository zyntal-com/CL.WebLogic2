using System.Net;
using System.Security.Cryptography;
using CL.WebLogic.Booking.Models;
using CL.WebLogic.Caching.Services;
using CL.WebLogic.Configuration.Services;
using CL.WebLogic.Runtime.Models;
using CL.WebLogic.Security.Audit;
using CL.WebLogic.Security.RateLimiting;
using CodeLogic.Core.Results;
using Microsoft.AspNetCore.Http;

namespace CL.WebLogic.Booking.Services;

/// <summary>
/// Holding and booking for the visitor of a request, signed in or not. A cookie knows the visitor again; the limits also
/// count against the user or the address, so throwing the cookie away does not help. Times are kept apart per tenant.
/// The site decides which times exist: only pass on a time it offers. What these methods answer depends on who asks,
/// so a response that used them is sent as <c>private, no-store</c> and never cached.
/// </summary>
public sealed class WebBookings
{
    /// <summary>The cookie that knows a visitor again. It is only set when bookings are used.</summary>
    public const string CookieName = "wl_booking";

    private static readonly object ItemKey = new();
    private readonly IWebBookingStore _store;
    private readonly IWebIpHasher _addresses;
    private readonly WebLogicConfigHolder _config;
    private readonly TimeProvider _time;

    /// <summary>Creates the service.</summary>
    public WebBookings(IWebBookingStore store, IWebIpHasher addresses, WebLogicConfigHolder config, TimeProvider? time = null)
    {
        _store = store ?? throw new ArgumentNullException(nameof(store));
        _addresses = addresses ?? throw new ArgumentNullException(nameof(addresses));
        _config = config ?? throw new ArgumentNullException(nameof(config));
        _time = time ?? TimeProvider.System;
    }

    /// <summary>The times of <paramref name="offered"/> that have not begun and that this visitor can still have.</summary>
    public async ValueTask<IReadOnlyList<WebBookingTime>> FreeAsync(WebRequestContext request, IEnumerable<WebBookingTime> offered, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(request);
        ArgumentNullException.ThrowIfNull(offered);
        var now = _time.GetUtcNow();
        var visitor = Visitor(request).Id;
        var free = new List<WebBookingTime>();
        foreach (var group in offered.Where(t => t.Start > now).GroupBy(t => t.Resource, StringComparer.Ordinal))
        {
            var times = group.Select(t => (Offered: t, Kept: Scoped(request, t))).ToList();
            var taken = await _store.TakenAsync(times[0].Kept.Resource, times.Min(t => t.Kept.Start), times.Max(t => t.Kept.End), visitor, cancellationToken).ConfigureAwait(false);
            free.AddRange(times.Where(t => !taken.Any(t.Kept.Overlaps)).Select(t => t.Offered));
        }
        return [.. free.OrderBy(t => t.Start)];
    }

    /// <summary>Holds a time for this visitor and says until when.</summary>
    public ValueTask<Result<DateTimeOffset>> HoldAsync(WebRequestContext request, WebBookingTime time, CancellationToken cancellationToken) =>
        _store.HoldAsync(Scoped(request, time), Visitor(request), cancellationToken);

    /// <summary>Books a time for this visitor, when the form is in order.</summary>
    public ValueTask<Result> BookAsync(WebRequestContext request, WebBookingTime time, CancellationToken cancellationToken) =>
        _store.BookAsync(Scoped(request, time), Visitor(request), cancellationToken);

    /// <summary>Lets go of what this visitor holds.</summary>
    public ValueTask ReleaseAsync(WebRequestContext request, CancellationToken cancellationToken) =>
        _store.ReleaseAsync(Visitor(request).Id, cancellationToken);

    /// <summary>
    /// Takes away a booking this visitor made (the same cookie, or the same signed-in user); false when there is no
    /// such booking.
    /// </summary>
    public ValueTask<bool> CancelAsync(WebRequestContext request, WebBookingTime time, CancellationToken cancellationToken) =>
        _store.CancelAsync(Scoped(request, time), Visitor(request), cancellationToken);

    /// <summary>Takes a booking away whoever made it. Check first that this user may (staff, for example).</summary>
    public ValueTask<bool> CancelAnyAsync(WebRequestContext request, WebBookingTime time, CancellationToken cancellationToken) =>
        _store.CancelAsync(Scoped(request, time), null, cancellationToken);

    /// <summary>
    /// The resource name the store is given for a tenant: the tenant's id, a line feed, then the resource; the resource
    /// alone without a tenant. For code that calls <see cref="IWebBookingStore"/> outside a request.
    /// </summary>
    public static string ResourceOf(string? tenantId, string resource) =>
        tenantId is { Length: > 0 } ? tenantId + "\n" + resource : resource;

    /// <summary>The visitor of this request; the first call sets the cookie when there is none.</summary>
    public WebBookingVisitor Visitor(WebRequestContext request)
    {
        ArgumentNullException.ThrowIfNull(request);
        // Also for a visitor who has the cookie already: what follows is about this visitor alone.
        WebResponsePrivacy.MarkPersonal(request.HttpContext);
        if (request.Items.TryGetValue(ItemKey, out var seen) && seen is WebBookingVisitor known)
            return known;

        var id = request.GetCookie(CookieName);
        if (id is not { Length: 32 } || !id.All(char.IsAsciiHexDigitLower))
        {
            id = Convert.ToHexStringLower(RandomNumberGenerator.GetBytes(16));
            request.HttpContext.Response.Cookies.Append(CookieName, id,
                new CookieOptions { HttpOnly = true, IsEssential = true, SameSite = SameSiteMode.Lax, Secure = request.IsHttps, Path = "/", MaxAge = TimeSpan.FromDays(1) });
        }

        var visitor = new WebBookingVisitor(id, Source(request));
        request.Items[ItemKey] = visitor;
        return visitor;
    }

    private string Source(WebRequestContext request)
    {
        if (request.Identity.IsAuthenticated)
            return $"{WebBookingVisitor.UserSource}{request.Security.TenantId}/{request.Identity.UserId}";
        // An IPv6 subscriber has a whole network of addresses, so the network counts as one.
        var network = ClientAddressKey.For(request.Security.ClientIp, _config.Current.Security.RateLimits.Ipv6PrefixLength);
        var address = IPAddress.TryParse(network.Split('/')[0], out var parsed) ? parsed : null;
        return "ip:" + (_addresses.Hash(address) ?? "unknown");
    }

    private static WebBookingTime Scoped(WebRequestContext request, WebBookingTime time)
    {
        ArgumentNullException.ThrowIfNull(request);
        ArgumentNullException.ThrowIfNull(time);
        return request.Security.TenantId is { Length: > 0 } tenant ? new WebBookingTime(ResourceOf(tenant, time.Resource), time.Start, time.End) : time;
    }
}
