namespace Showcase.Welcome;

/// <summary>
/// The times somebody can be called. A chosen time is held for a while, so nobody takes it while the form is finished.
/// Kept in memory: it is a sample's calendar.
/// </summary>
public sealed class CallTimes
{
    private static readonly TimeSpan HoldFor = TimeSpan.FromMinutes(10);
    private const int DaysAhead = 60;
    private const int MostHolds = 2000;
    private readonly Dictionary<(DateOnly Day, TimeOnly Time), (string Who, DateTimeOffset Until)> _held = [];
    private readonly Lock _lock = new();
    private readonly TimeProvider _time;

    /// <summary>Creates the calendar.</summary>
    public CallTimes(TimeProvider time) => _time = time;

    /// <summary>How many times each day of a month has left for this visitor; full days are left out.</summary>
    public IReadOnlyDictionary<string, int> Month(int year, int month, string who)
    {
        var days = new Dictionary<string, int>();
        // By number: the day after the last month there is cannot be written.
        foreach (var number in Enumerable.Range(1, DateTime.DaysInMonth(year, month)))
            if (new DateOnly(year, month, number) is var day && Free(day, who) is { Count: > 0 } free)
                days[day.ToString("yyyy-MM-dd", System.Globalization.CultureInfo.InvariantCulture)] = free.Count;
        return days;
    }

    /// <summary>The free times of a day.</summary>
    public IReadOnlyList<TimeOnly> Free(DateOnly day, string who)
    {
        var now = _time.GetLocalNow();
        var today = DateOnly.FromDateTime(now.DateTime);
        if (day <= today || day > today.AddDays(DaysAhead) || day.DayOfWeek is DayOfWeek.Saturday or DayOfWeek.Sunday || day is { Month: 12, Day: 24 or 25 or 26 or 31 } or { Month: 1, Day: 1 })
            return [];
        lock (_lock)
            return [.. Enumerable.Range(0, 13).Select(i => new TimeOnly(9, 0).AddMinutes(i * 30))
                .Where(time => !Busy(day, time) && !(_held.TryGetValue((day, time), out var hold) && hold.Until > now && hold.Who != who))];
    }

    /// <summary>Holds a time for a visitor and lets go of the one held before; false when somebody was faster.</summary>
    public bool Hold(DateOnly day, TimeOnly time, string who, bool forGood = false)
    {
        if (!Free(day, who).Contains(time))
            return false;
        var now = _time.GetLocalNow();
        lock (_lock)
        {
            foreach (var old in _held.Where(h => h.Value.Until <= now || h.Value.Who == who).Select(h => h.Key).ToList())
                _held.Remove(old);
            if (_held.Count >= MostHolds || _held.ContainsKey((day, time)))
                return false;
            // For good belongs to nobody any more: the same visitor can book again without letting go of it.
            _held[(day, time)] = forGood ? ("booked", DateTimeOffset.MaxValue) : (who, now + HoldFor);
            return true;
        }
    }

    /// <summary>Other appointments, made up but always the same.</summary>
    private static bool Busy(DateOnly day, TimeOnly time) => (day.DayNumber * 31 + time.Hour * 7 + time.Minute) % 5 is 0 or 3 || day.DayNumber % 11 == 0;
}
