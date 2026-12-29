# Booking times

Let a visitor pick a time: held for a short while so nobody takes it while the form is finished, then booked. A clash
is refused. Which times exist is the site's business (opening hours, a database, a calendar); WebLogic keeps who has
what. It works for anonymous visitors.

```csharp
web.AddBookings();   // kept in memory; see "Your own store"
```

## Offer, hold, book

A `WebBookingTime` is a resource (any name: a room, a person, a table), a start and an end. Two times of one resource
clash when they overlap; one may begin where the other ends. Inject `WebBookings` where you handle requests:

```csharp
var nine = new DateTimeOffset(2030, 3, 4, 9, 0, 0, TimeSpan.Zero);
WebBookingTime[] offered =
[
    new("chair-1", nine, nine.AddMinutes(30)),
    new("chair-1", nine.AddMinutes(30), nine.AddMinutes(60))
];

// What this visitor can still have (their own hold included).
var free = await bookings.FreeAsync(request, offered, cancellationToken);

// The visitor picked one.
var held = await bookings.HoldAsync(request, offered[0], cancellationToken);
if (held.IsFailure)
    return WebResult.Problem(WebErrorStatus.For(held.Error), "Taken", WebErrorStatus.Detail(held.Error));

// The form arrived and is in order.
var booked = await bookings.BookAsync(request, offered[0], cancellationToken);
```

Only hold or book a time you offer: look the posted value up in your own list, never build a `WebBookingTime` from it
unchecked. Give the routes a [rate limit](security-pipeline.md), and keep the usual CSRF protection on the posts.

| Method | Does |
|---|---|
| `FreeAsync` | The offered times that have not begun and that this visitor can have |
| `HoldAsync` | Holds a time and returns when the hold ends |
| `BookAsync` | Turns the visitor's hold into a booking; a free time needs no hold |
| `ReleaseAsync` | Lets go of the visitor's holds |
| `CancelAsync` | Removes a booking this visitor made (same cookie, or same signed-in user) |
| `CancelAnyAsync` | Removes anybody's booking: check first that the user may, staff for example |

A failure has a code from `WebBookingErrorCodes`: `Taken` and `TooMany` are conflicts (409), `Past` a validation error
(400), `Full` unavailable (503). Booking what this visitor has already booked succeeds, so a form sent twice is not
refused.

What these methods answer depends on who asks. A response that used them is sent as `Cache-Control: private,
no-store` and is never [output cached](caching.md), whatever the route says. Do not put free times in a fragment cache.

WebLogic keeps who has which time, not what the booking is about: keep names, notes and the like in your own records.
The `wl_booking` cookie lasts one day, so an anonymous visitor can cancel only that long.

To show a chosen time disappearing in other windows, publish a [realtime](realtime.md) message after a hold or a
booking and let the page load its times again.

## Limits

```csharp
web.AddBookings(new WebBookingLimits { HoldFor = TimeSpan.FromMinutes(5), MaxHoldsPerVisitor = 3 });
```

| Limit | Default | |
|---|---|---|
| `HoldFor` | 10 minutes | Holding a time that is still held does not extend it; one let go of and held again starts over |
| `MaxHoldsPerVisitor` | 1 | One more lets go of the oldest |
| `MaxHoldsPerSource` | 5 | Per signed-in user, otherwise per address (IPv6: per /64) |
| `MaxBookingsPerSource` | 50 | Bookings that have not ended |
| `MaxHolds` | 1000 | Holds in the whole store, so holds alone cannot use up the room for bookings |
| `MaxEntries` | 10000 | Holds and bookings together; a full store refuses |

Every limit must be above zero.

A visitor is known by the `wl_booking` cookie, set the first time bookings are used. Whoever throws it away is still
counted by address, which is kept as a keyed hash. Behind a proxy, set up
[forwarded headers](security-pipeline.md), or all visitors share one address. Times are kept apart per tenant, but
`MaxHolds` and `MaxEntries` are shared by all of them.

The limits slow abuse down; they do not stop it. Somebody with many addresses (or many IPv6 /64 networks) gets the
limits once for each, can take up all the holds or the whole store, and can hold a time again each time the hold ends.
Where a time is valuable, require sign-in or a verified e-mail address or phone number before booking.

## Your own store

The in-memory store forgets everything on a restart and works on one server only: outside Development WebLogic warns
about it, and a [cluster](../scenarios/cluster.md) refuses it. Implement `IWebBookingStore` and register it:

```csharp
web.UseBookingStore<MyBookingStore>();
```

A store must check for a clash and write in one step (a transaction or a unique key), and apply `WebBookingLimits`,
which it can take in its constructor. Booking what the same visitor id has booked succeeds, and `CancelAsync` with an
owner removes only what `owner.Owns` the booking, in the same step. Resources of a tenant arrive as
`WebBookings.ResourceOf(tenantId, resource)`: the tenant's id, a line feed, then the resource. Code outside a request
(a background job, an admin tool) passes the same to the store.

Addresses are kept as a hash keyed with `Security.Audit.IpHashKey`. Set it when the store outlives the process: with no
key, each server and each restart makes up its own and counts the same address again.

The Showcase sample's welcome guide uses all of this (`samples/Showcase/Pages/WelcomePages.cs`).
