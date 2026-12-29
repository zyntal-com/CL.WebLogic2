using CL.WebLogic.Booking.Models;
using CL.WebLogic.Booking.Services;
using CodeLogic.Core.Results;

namespace CL.WebLogic.Tests.Booking;

public sealed class BookingStoreTests
{
    private sealed class Clock : TimeProvider
    {
        public DateTimeOffset Now { get; set; } = new(2030, 3, 4, 8, 0, 0, TimeSpan.Zero);

        public override DateTimeOffset GetUtcNow() => Now;
    }

    private readonly Clock _clock = new();
    private static readonly WebBookingVisitor Ada = new("ada", "ip:1");
    private static readonly WebBookingVisitor Bob = new("bob", "ip:2");

    private InMemoryBookingStore Store(WebBookingLimits? limits = null) => new(limits, _clock);

    private static WebBookingTime At(int hour, int minutes = 60, string resource = "room")
    {
        var start = new DateTimeOffset(2030, 3, 4, hour, 0, 0, TimeSpan.Zero);
        return new WebBookingTime(resource, start, start.AddMinutes(minutes));
    }

    private static async Task<string?> HoldAsync(InMemoryBookingStore store, WebBookingTime time, WebBookingVisitor visitor) =>
        (await store.HoldAsync(time, visitor, default)).Error?.Code;

    private static async Task<string?> BookAsync(InMemoryBookingStore store, WebBookingTime time, WebBookingVisitor visitor) =>
        (await store.BookAsync(time, visitor, default)).Error?.Code;

    private static Task<IReadOnlyList<WebBookingTime>> TakenAsync(InMemoryBookingStore store, string? visitor = null) =>
        store.TakenAsync("room", At(0).Start, At(23).End, visitor, default).AsTask();

    [Fact]
    public async Task An_overlapping_time_is_refused_and_an_adjoining_one_is_not()
    {
        var store = Store();
        Assert.Null(await HoldAsync(store, At(10), Ada));
        Assert.Equal(WebBookingErrorCodes.Taken, await HoldAsync(store, At(9, 90), Bob));
        Assert.Equal(WebBookingErrorCodes.Taken, await BookAsync(store, At(10, 30), Bob));
        Assert.Null(await HoldAsync(store, At(10, resource: "other"), Bob));
        Assert.Null(await HoldAsync(store, At(11), Bob));
        Assert.Null(await HoldAsync(store, At(9), Bob));
    }

    [Fact]
    public async Task A_hold_runs_out_and_asking_again_does_not_make_it_longer()
    {
        var store = Store();
        var first = await store.HoldAsync(At(10), Ada, default);
        _clock.Now += TimeSpan.FromMinutes(6);
        Assert.Equal(first.Value, (await store.HoldAsync(At(10), Ada, default)).Value);
        Assert.Single(await TakenAsync(store));
        Assert.Empty(await TakenAsync(store, Ada.Id));
        _clock.Now += TimeSpan.FromMinutes(5);
        Assert.Empty(await TakenAsync(store));
        Assert.Null(await HoldAsync(store, At(10), Bob));
    }

    [Fact]
    public async Task A_visitor_holds_so_many_and_the_oldest_makes_room()
    {
        var store = Store(new WebBookingLimits { MaxHoldsPerVisitor = 2 });
        await HoldAsync(store, At(10), Ada);
        await HoldAsync(store, At(11), Ada);
        await HoldAsync(store, At(12), Ada);
        Assert.Equal([At(11), At(12)], await TakenAsync(store));

        // A refused one costs nothing.
        await HoldAsync(store, At(14), Bob);
        Assert.Equal(WebBookingErrorCodes.Taken, await HoldAsync(store, At(14), Ada));
        Assert.Equal([At(11), At(12), At(14)], await TakenAsync(store));

        await store.ReleaseAsync(Ada.Id, default);
        Assert.Equal([At(14)], await TakenAsync(store));
    }

    [Fact]
    public async Task A_new_cookie_does_not_get_around_the_limits_of_the_source()
    {
        var store = Store(new WebBookingLimits { MaxHoldsPerSource = 2, MaxBookingsPerSource = 1 });
        Assert.Null(await HoldAsync(store, At(10), new("a", "ip:1")));
        Assert.Null(await HoldAsync(store, At(11), new("b", "ip:1")));
        Assert.Equal(WebBookingErrorCodes.TooMany, await HoldAsync(store, At(12), new("c", "ip:1")));
        Assert.Null(await HoldAsync(store, At(12), Bob));
        Assert.Null(await BookAsync(store, At(10), new("a", "ip:1")));
        Assert.Equal(WebBookingErrorCodes.TooMany, await BookAsync(store, At(13), new("d", "ip:1")));
    }

    [Fact]
    public async Task A_booking_stays_until_it_is_cancelled_or_over()
    {
        var store = Store();
        await HoldAsync(store, At(10), Ada);
        Assert.Null(await BookAsync(store, At(10), Ada));
        await store.ReleaseAsync(Ada.Id, default);
        Assert.Null(await HoldAsync(store, At(12), Ada)); // does not replace the booking
        _clock.Now += TimeSpan.FromHours(1);
        Assert.Equal(WebBookingErrorCodes.Taken, await HoldAsync(store, At(10), Ada));
        Assert.Equal([At(10)], await TakenAsync(store, Ada.Id));

        Assert.True(await store.CancelAsync(At(10), null, default));
        Assert.False(await store.CancelAsync(At(10), null, default));
        Assert.Null(await BookAsync(store, At(10), Bob));
        _clock.Now += TimeSpan.FromHours(3);
        Assert.Empty(await TakenAsync(store));
        Assert.Equal(WebBookingErrorCodes.Past, await HoldAsync(store, At(10), Bob));
    }

    [Fact]
    public async Task A_full_store_refuses_and_keeps_what_it_has()
    {
        var store = Store(new WebBookingLimits { MaxEntries = 2 });
        await HoldAsync(store, At(10), Ada);
        await BookAsync(store, At(11), Bob);
        var full = await store.HoldAsync(At(12), new("c", null), default);
        Assert.Equal(WebBookingErrorCodes.Full, full.Error?.Code);
        Assert.IsType<UnavailableError>(full.Error);
        Assert.Equal(WebBookingErrorCodes.Full, await BookAsync(store, At(12), new("c", null)));
        // Replacing one's own hold, or booking it, needs no room.
        Assert.Null(await HoldAsync(store, At(13), Ada));
        Assert.Null(await BookAsync(store, At(13), Ada));
        Assert.Equal([At(11), At(13)], await TakenAsync(store));
    }

    [Fact]
    public async Task Booking_the_same_time_twice_succeeds_for_the_one_who_has_it()
    {
        var store = Store(new WebBookingLimits { MaxBookingsPerSource = 1 });
        Assert.Null(await BookAsync(store, At(10), Ada));
        Assert.Null(await BookAsync(store, At(10), Ada));
        Assert.Single(await TakenAsync(store));
        Assert.Equal(WebBookingErrorCodes.Taken, await BookAsync(store, At(10), Bob));
        Assert.Equal(WebBookingErrorCodes.Taken, await BookAsync(store, At(10, 30), Bob));
    }

    [Fact]
    public async Task A_booking_is_taken_back_by_its_visitor_or_signed_in_user_only()
    {
        var store = Store();
        await BookAsync(store, At(10), new("a", "user:/ada"));
        await BookAsync(store, At(11), new("b", "ip:1"));
        Assert.False(await store.CancelAsync(At(10), Bob, default));
        Assert.False(await store.CancelAsync(At(11), new("other", "ip:1"), default)); // an address owns nothing
        Assert.True(await store.CancelAsync(At(10), new("other", "user:/ada"), default));
        Assert.True(await store.CancelAsync(At(11), new("b", "ip:9"), default));
    }

    [Fact]
    public async Task Holds_alone_do_not_take_the_room_bookings_need()
    {
        var store = Store(new WebBookingLimits { MaxHolds = 2, MaxEntries = 4 });
        Assert.Null(await HoldAsync(store, At(10), new("a", "ip:1")));
        Assert.Null(await HoldAsync(store, At(11), new("b", "ip:2")));
        Assert.Equal(WebBookingErrorCodes.Full, await HoldAsync(store, At(12), new("c", "ip:3")));
        Assert.Null(await HoldAsync(store, At(13), new("a", "ip:1"))); // replacing its own needs no room
        Assert.Null(await BookAsync(store, At(14), new("c", "ip:3")));
        Assert.Null(await BookAsync(store, At(15), new("d", "ip:4")));
    }

    [Fact]
    public void A_limit_of_nothing_is_refused()
    {
        WebBookingLimits[] wrong =
        [
            new() { HoldFor = TimeSpan.Zero }, new() { MaxHoldsPerVisitor = 0 }, new() { MaxHoldsPerSource = 0 },
            new() { MaxBookingsPerSource = -1 }, new() { MaxHolds = 0 }, new() { MaxEntries = 0 }
        ];
        foreach (var limits in wrong)
        {
            Assert.Throws<ArgumentOutOfRangeException>(() => Store(limits));
            Assert.Throws<ArgumentOutOfRangeException>(limits.Validate);
        }
        new WebBookingLimits().Validate();
    }

    [Fact]
    public async Task Of_many_at_once_one_gets_the_time()
    {
        var store = Store();
        var results = await Task.WhenAll(Enumerable.Range(0, 50).Select(i => Task.Run(() => HoldAsync(store, At(10), new($"v{i}", null)))));
        Assert.Single(results, code => code is null);
    }
}
