namespace CL.WebLogic.Booking.Models;

/// <summary>
/// A time that can be held and booked: what it is of (a room, a person, a table: any name the site chooses), when it
/// begins and when it ends. Two times of the same resource clash when they overlap; one may begin where the other ends.
/// </summary>
public sealed record WebBookingTime
{
    /// <summary>Creates the time.</summary>
    public WebBookingTime(string resource, DateTimeOffset start, DateTimeOffset end)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(resource);
        ArgumentOutOfRangeException.ThrowIfLessThanOrEqual(end, start);
        Resource = resource;
        Start = start;
        End = end;
    }

    /// <summary>What is booked.</summary>
    public string Resource { get; }

    /// <summary>When it begins.</summary>
    public DateTimeOffset Start { get; }

    /// <summary>When it ends (not part of the time itself).</summary>
    public DateTimeOffset End { get; }

    /// <summary>True when both are of one resource and share some of the time.</summary>
    public bool Overlaps(WebBookingTime other)
    {
        ArgumentNullException.ThrowIfNull(other);
        return string.Equals(Resource, other.Resource, StringComparison.Ordinal) && Start < other.End && other.Start < End;
    }
}
