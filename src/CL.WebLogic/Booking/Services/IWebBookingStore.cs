using CL.WebLogic.Booking.Models;
using CodeLogic.Core.Results;

namespace CL.WebLogic.Booking.Services;

/// <summary>
/// Keeps holds and bookings. A store checks for a clash and writes in one step, so of two visitors asking for
/// overlapping times only one gets one, and it applies <see cref="WebBookingLimits"/>. Failures carry a
/// <see cref="WebBookingErrorCodes"/> code. Which times exist is the site's business, not the store's, and so is what
/// a booking is about (names, notes): the site keeps its own record of that. With tenants, <see cref="WebBookings"/>
/// passes each resource as <see cref="WebBookings.ResourceOf"/>.
/// </summary>
public interface IWebBookingStore
{
    /// <summary>Holds the time for the visitor and says until when.</summary>
    ValueTask<Result<DateTimeOffset>> HoldAsync(WebBookingTime time, WebBookingVisitor visitor, CancellationToken cancellationToken);

    /// <summary>
    /// Books the time: the visitor's own hold becomes a booking, and a free time needs no hold. Booking exactly what
    /// this visitor id has already booked succeeds and changes nothing, so a form sent twice is not refused.
    /// </summary>
    ValueTask<Result> BookAsync(WebBookingTime time, WebBookingVisitor visitor, CancellationToken cancellationToken);

    /// <summary>Lets go of everything the visitor holds. Bookings stay.</summary>
    ValueTask ReleaseAsync(string visitorId, CancellationToken cancellationToken);

    /// <summary>
    /// Takes a booking of exactly this time away; false when there is none, or when <paramref name="owner"/> does not
    /// own it (<see cref="WebBookingVisitor.Owns"/>), checked in the same step. A null owner takes away anybody's
    /// booking: the caller has decided that it may.
    /// </summary>
    ValueTask<bool> CancelAsync(WebBookingTime time, WebBookingVisitor? owner, CancellationToken cancellationToken);

    /// <summary>
    /// The held and booked times of a resource that overlap <paramref name="since"/> to <paramref name="until"/>,
    /// without what <paramref name="visitorId"/> only holds.
    /// </summary>
    ValueTask<IReadOnlyList<WebBookingTime>> TakenAsync(string resource, DateTimeOffset since, DateTimeOffset until, string? visitorId, CancellationToken cancellationToken);
}
