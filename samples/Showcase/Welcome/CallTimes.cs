using CL.WebLogic.Booking.Models;

namespace Showcase.Welcome;

/// <summary>
/// The times this shop can call somebody. Which of them are still free, and who holds one, is WebLogic's bookings
/// (<c>web.AddBookings()</c>).
/// </summary>
public sealed class CallTimes
{
    private const int DaysAhead = 60;
    private readonly TimeProvider _time;

    /// <summary>Creates the calendar.</summary>
    public CallTimes(TimeProvider time) => _time = time;

    /// <summary>The times offered on a day: half hours from 9 to 15 on the working days ahead.</summary>
    public IEnumerable<WebBookingTime> Offered(DateOnly day)
    {
        var today = DateOnly.FromDateTime(_time.GetLocalNow().DateTime);
        if (day <= today || day > today.AddDays(DaysAhead) || day.DayOfWeek is DayOfWeek.Saturday or DayOfWeek.Sunday || day is { Month: 12, Day: 24 or 25 or 26 or 31 } or { Month: 1, Day: 1 })
            return [];
        return Enumerable.Range(0, 13).Select(i => new TimeOnly(9, 0).AddMinutes(i * 30)).Where(time => !Busy(day, time)).Select(time => At(day, time));
    }

    /// <summary>The offered times of a month.</summary>
    public IEnumerable<WebBookingTime> Month(int year, int month) =>
        // By number: the day after the last month there is cannot be written.
        Enumerable.Range(1, DateTime.DaysInMonth(year, month)).SelectMany(number => Offered(new DateOnly(year, month, number)));

    /// <summary>The offered time that begins then, or null: only an offered time is ever held.</summary>
    public WebBookingTime? Find(DateOnly day, TimeOnly time) => Offered(day).FirstOrDefault(t => TimeOnly.FromDateTime(t.Start.DateTime) == time);

    private WebBookingTime At(DateOnly day, TimeOnly time)
    {
        var local = day.ToDateTime(time);
        var start = new DateTimeOffset(local, _time.LocalTimeZone.GetUtcOffset(local));
        return new WebBookingTime("call", start, start.AddMinutes(30));
    }

    /// <summary>Other appointments, made up but always the same.</summary>
    private static bool Busy(DateOnly day, TimeOnly time) => (day.DayNumber * 31 + time.Hour * 7 + time.Minute) % 5 is 0 or 3 || day.DayNumber % 11 == 0;
}
