namespace CL.WebLogic.Booking.Models;

/// <summary>How long a time is held and how much one visitor, one source and the whole store may hold. A store applies them.</summary>
public sealed record WebBookingLimits
{
    /// <summary>
    /// How long a hold lasts. Asking again for a time that is still held does not make it longer; a time that was let
    /// go of and is asked for again gets a new hold.
    /// </summary>
    public TimeSpan HoldFor { get; init; } = TimeSpan.FromMinutes(10);

    /// <summary>Times one visitor holds at once; holding one more lets go of the oldest.</summary>
    public int MaxHoldsPerVisitor { get; init; } = 1;

    /// <summary>Times held at once by one source (a user or an address).</summary>
    public int MaxHoldsPerSource { get; init; } = 5;

    /// <summary>Bookings that have not ended yet, per source.</summary>
    public int MaxBookingsPerSource { get; init; } = 50;

    /// <summary>Times held at once in the whole store, so that holds alone never take the room bookings need.</summary>
    public int MaxHolds { get; init; } = 1_000;

    /// <summary>Holds and bookings together in the store. A full store refuses; it never lets go of one to make room.</summary>
    public int MaxEntries { get; init; } = 10_000;

    /// <summary>Throws when a limit is zero or less: it would not mean what it says.</summary>
    public void Validate()
    {
        ArgumentOutOfRangeException.ThrowIfLessThanOrEqual(HoldFor, TimeSpan.Zero);
        ArgumentOutOfRangeException.ThrowIfNegativeOrZero(MaxHoldsPerVisitor);
        ArgumentOutOfRangeException.ThrowIfNegativeOrZero(MaxHoldsPerSource);
        ArgumentOutOfRangeException.ThrowIfNegativeOrZero(MaxBookingsPerSource);
        ArgumentOutOfRangeException.ThrowIfNegativeOrZero(MaxHolds);
        ArgumentOutOfRangeException.ThrowIfNegativeOrZero(MaxEntries);
    }
}
