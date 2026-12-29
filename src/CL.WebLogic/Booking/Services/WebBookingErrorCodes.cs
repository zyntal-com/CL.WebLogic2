namespace CL.WebLogic.Booking.Services;

/// <summary>The <c>Error.Code</c> values a booking store returns. The error's kind gives the HTTP status.</summary>
public static class WebBookingErrorCodes
{
    /// <summary>Somebody else holds or has booked the time, or a part of it (a conflict).</summary>
    public const string Taken = "weblogic.booking.taken";

    /// <summary>The time has already begun (a validation error).</summary>
    public const string Past = "weblogic.booking.past";

    /// <summary>The visitor's source holds or has booked as much as it may (a conflict).</summary>
    public const string TooMany = "weblogic.booking.too_many";

    /// <summary>The store is full (unavailable).</summary>
    public const string Full = "weblogic.booking.full";
}
