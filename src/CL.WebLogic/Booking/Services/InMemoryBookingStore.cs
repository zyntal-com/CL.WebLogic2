using CL.WebLogic.Booking.Models;
using CL.WebLogic.Security.Services;
using CodeLogic.Core.Results;

namespace CL.WebLogic.Booking.Services;

/// <summary>
/// Holds and bookings in this process, bounded by <see cref="WebBookingLimits.MaxEntries"/>. Bookings are lost on
/// restart, and times that have ended are forgotten: a site that must keep them brings its own store.
/// </summary>
public sealed class InMemoryBookingStore : IWebBookingStore, IWebDevelopmentStore, IWebNodeLocalStore
{
    private readonly List<Entry> _entries = []; // oldest first
    private readonly Lock _lock = new();
    private readonly WebBookingLimits _limits;
    private readonly TimeProvider _time;

    /// <summary>Creates the store.</summary>
    public InMemoryBookingStore(WebBookingLimits? limits = null, TimeProvider? time = null)
    {
        _limits = limits ?? new WebBookingLimits();
        _limits.Validate();
        _time = time ?? TimeProvider.System;
    }

    /// <inheritdoc/>
    public ValueTask<Result<DateTimeOffset>> HoldAsync(WebBookingTime time, WebBookingVisitor visitor, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(time);
        ArgumentNullException.ThrowIfNull(visitor);
        lock (_lock)
        {
            var now = Sweep();
            if (Refusal(time, visitor.Id, now) is { } refused)
                return Held(Result<DateTimeOffset>.Failure(refused));
            var mine = _entries.Where(e => e.Until is not null && e.VisitorId == visitor.Id).ToList();
            if (mine.FirstOrDefault(e => e.Time == time) is { Until: { } until })
                return Held(Result<DateTimeOffset>.Success(until));

            // What overlaps is replaced, and then the oldest until there is room for one more.
            var replaced = mine.Where(e => e.Time.Overlaps(time)).ToList();
            var kept = mine.Except(replaced).ToList();
            replaced.AddRange(kept.Take(Math.Max(0, kept.Count - _limits.MaxHoldsPerVisitor + 1)));
            if (visitor.Source is not null && _entries.Count(e => e.Until is not null && e.Source == visitor.Source && !replaced.Contains(e)) >= _limits.MaxHoldsPerSource)
                return Held(Result<DateTimeOffset>.Failure(TooMany()));
            if (_entries.Count - replaced.Count >= _limits.MaxEntries
                || _entries.Count(e => e.Until is not null) - replaced.Count >= _limits.MaxHolds)
                return Held(Result<DateTimeOffset>.Failure(Full()));

            _entries.RemoveAll(replaced.Contains);
            var expires = now + _limits.HoldFor;
            _entries.Add(new Entry(time, visitor.Id, visitor.Source, expires));
            return Held(Result<DateTimeOffset>.Success(expires));
        }

        static ValueTask<Result<DateTimeOffset>> Held(Result<DateTimeOffset> result) => ValueTask.FromResult(result);
    }

    /// <inheritdoc/>
    public ValueTask<Result> BookAsync(WebBookingTime time, WebBookingVisitor visitor, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(time);
        ArgumentNullException.ThrowIfNull(visitor);
        lock (_lock)
        {
            var now = Sweep();
            if (_entries.Any(e => e.Until is null && e.Time == time && e.VisitorId == visitor.Id))
                return ValueTask.FromResult(Result.Success());
            if (Refusal(time, visitor.Id, now) is { } refused)
                return ValueTask.FromResult(Result.Failure(refused));
            if (visitor.Source is not null && _entries.Count(e => e.Until is null && e.Source == visitor.Source) >= _limits.MaxBookingsPerSource)
                return ValueTask.FromResult(Result.Failure(TooMany()));
            // After Refusal, what still overlaps is the visitor's own hold.
            var own = _entries.Count(e => e.Time.Overlaps(time));
            if (_entries.Count - own >= _limits.MaxEntries)
                return ValueTask.FromResult(Result.Failure(Full()));

            _entries.RemoveAll(e => e.Time.Overlaps(time));
            _entries.Add(new Entry(time, visitor.Id, visitor.Source, null));
            return ValueTask.FromResult(Result.Success());
        }
    }

    /// <inheritdoc/>
    public ValueTask ReleaseAsync(string visitorId, CancellationToken cancellationToken)
    {
        lock (_lock)
            _entries.RemoveAll(e => e.Until is not null && e.VisitorId == visitorId);
        return ValueTask.CompletedTask;
    }

    /// <inheritdoc/>
    public ValueTask<bool> CancelAsync(WebBookingTime time, WebBookingVisitor? owner, CancellationToken cancellationToken)
    {
        lock (_lock)
            return ValueTask.FromResult(_entries.RemoveAll(e =>
                e.Until is null && e.Time == time && (owner is null || owner.Owns(new WebBookingVisitor(e.VisitorId, e.Source)))) > 0);
    }

    /// <inheritdoc/>
    public ValueTask<IReadOnlyList<WebBookingTime>> TakenAsync(string resource, DateTimeOffset since, DateTimeOffset until, string? visitorId, CancellationToken cancellationToken)
    {
        lock (_lock)
        {
            Sweep();
            IReadOnlyList<WebBookingTime> taken = [.. _entries
                .Where(e => e.Time.Resource == resource && e.Time.Start < until && since < e.Time.End && (e.Until is null || e.VisitorId != visitorId))
                .Select(e => e.Time)
                .OrderBy(t => t.Start)];
            return ValueTask.FromResult(taken);
        }
    }

    private DateTimeOffset Sweep()
    {
        var now = _time.GetUtcNow();
        _entries.RemoveAll(e => e.Until <= now || e.Time.End <= now);
        return now;
    }

    private Error? Refusal(WebBookingTime time, string visitorId, DateTimeOffset now)
    {
        if (time.Start <= now)
            return Error.Validation(WebBookingErrorCodes.Past, "That time has already begun.");
        return _entries.Any(e => e.Time.Overlaps(time) && (e.Until is null || e.VisitorId != visitorId))
            ? Error.Conflict(WebBookingErrorCodes.Taken, "That time has just been taken. Choose another one.")
            : null;
    }

    private static Error TooMany() => Error.Conflict(WebBookingErrorCodes.TooMany, "You cannot reserve more times just now.");

    private static Error Full() => Error.Unavailable(WebBookingErrorCodes.Full, "No more times can be reserved just now.");

    // Until is null for a booking.
    private sealed record Entry(WebBookingTime Time, string VisitorId, string? Source, DateTimeOffset? Until);
}
