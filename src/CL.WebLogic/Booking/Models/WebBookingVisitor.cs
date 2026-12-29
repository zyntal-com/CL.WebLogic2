namespace CL.WebLogic.Booking.Models;

/// <summary>
/// Who holds or books a time. <paramref name="Id"/> says whose a hold is; <paramref name="Source"/> is what the limits
/// that a visitor cannot shed by forgetting a cookie count against (the signed-in user, or the keyed hash of the
/// address). A null source is not limited: for the site's own code.
/// </summary>
public sealed record WebBookingVisitor(string Id, string? Source)
{
    /// <summary>How a <see cref="Source"/> that names a signed-in user begins.</summary>
    public const string UserSource = "user:";

    /// <summary>
    /// True when this visitor may take back what <paramref name="booker"/> booked: the same id, or the same signed-in
    /// user. An address says nothing about whose a booking is, as many people can share one.
    /// </summary>
    public bool Owns(WebBookingVisitor booker)
    {
        ArgumentNullException.ThrowIfNull(booker);
        return string.Equals(Id, booker.Id, StringComparison.Ordinal)
            || (Source?.StartsWith(UserSource, StringComparison.Ordinal) == true && string.Equals(Source, booker.Source, StringComparison.Ordinal));
    }
}
