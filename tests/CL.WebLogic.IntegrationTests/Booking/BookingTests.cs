using System.Globalization;
using System.Net;
using CL.WebLogic.Booking.Models;
using CL.WebLogic.Booking.Services;
using CL.WebLogic.Hosting.Services;
using CL.WebLogic.IntegrationTests.Security;
using CL.WebLogic.Results;
using CL.WebLogic.Security.Tenancy;
using CL.WebLogic.Security.Pipeline;
using CL.WebLogic.Configuration.Models;
using CL.WebLogic.Routing.Models;
using CL.WebLogic.Routing.Services;
using CL.WebLogic.Testing.Services;

namespace CL.WebLogic.IntegrationTests.Booking;

public sealed class BookingTests
{
    private static readonly DateTimeOffset Day = new(DateTime.UtcNow.Year + 1, 3, 4, 0, 0, 0, TimeSpan.Zero);

    private static WebBookingTime At(int hour) => new("room", Day.AddHours(hour), Day.AddHours(hour + 1));

    private static Task<WebLogicTestHost> StartAsync(WebBookingLimits? limits = null, Action<WebLogicConfig>? configure = null) => SecurityTestSite.StartAsync(configure, web =>
    {
        web.AddBookings(limits);
        web.UseTenantResolver<HeaderTenant>();
        web.AddContributor(new DelegateContributor(b =>
        {
            b.MapApi("/times", async (r, ct) =>
            {
                var free = await r.GetRequiredService<WebBookings>().FreeAsync(r, [At(10), At(11), At(12)], ct);
                return WebResult.Json(free.Select(t => t.Start.Hour));
            }).AllowAnonymous();
            b.MapApi("/cached-times", async (r, ct) =>
            {
                var free = await r.GetRequiredService<WebBookings>().FreeAsync(r, [At(10), At(11), At(12)], ct);
                return WebResult.Json(free.Select(t => t.Start.Hour)).WithHeader("Cache-Control", "public, max-age=600");
            }).AllowAnonymous().WithOutputCache("default");
            b.MapApi("/book", async (r, ct) =>
            {
                var booked = await r.GetRequiredService<WebBookings>().BookAsync(r, At(10), ct);
                return booked.IsSuccess ? WebResult.NoContent() : WebResult.Problem(WebErrorStatus.For(booked.Error), booked.Error!.Code);
            }).AllowAnonymous();
            b.MapApi("/cancel", async (r, ct) =>
                WebResult.Text(await r.GetRequiredService<WebBookings>().CancelAsync(r, At(10), ct) ? "yes" : "no")).AllowAnonymous();
            b.MapApi("/hold", async (r, ct) =>
            {
                var held = await r.GetRequiredService<WebBookings>().HoldAsync(r, At(int.Parse(r.GetQuery("hour")!, CultureInfo.InvariantCulture)), ct);
                return held.IsSuccess ? WebResult.NoContent() : WebResult.Problem(WebErrorStatus.For(held.Error), held.Error!.Code);
            }).AllowAnonymous();
        }), new WebContributorDescriptor { Id = "tests.booking", Name = "Booking" });
    });

    private sealed class HeaderTenant : IWebTenantResolver
    {
        public ValueTask<string?> ResolveAsync(WebSecurityContext context, CancellationToken cancellationToken) =>
            ValueTask.FromResult<string?>(context.HttpContext.Request.Headers["X-Tenant"].ToString() is { Length: > 0 } tenant ? tenant : null);
    }

    // The test client is the trusted proxy, so X-Forwarded-For says where a request comes from.
    private static void BehindProxy(WebLogicConfig config)
    {
        config.Security.ForwardedHeaders.Enabled = true;
        config.Security.ForwardedHeaders.TrustedProxies.Add("127.0.0.1");
    }

    private static async Task<(HttpStatusCode Status, string Body, string? Cookie)> GetAsync(
        WebLogicTestHost host, string path, string? cookie = null, string? from = null, string? tenant = null)
    {
        // Each caller keeps its own cookie, so the two visitors stay apart.
        using var client = new HttpClient(new HttpClientHandler { UseCookies = false }) { BaseAddress = host.Client.BaseAddress };
        var request = new HttpRequestMessage(HttpMethod.Get, path);
        if (cookie is not null)
            request.Headers.Add("Cookie", cookie);
        if (from is not null)
            request.Headers.Add("X-Forwarded-For", from);
        if (tenant is not null)
            request.Headers.Add("X-Tenant", tenant);
        var response = await client.SendAsync(request);
        var set = response.Headers.TryGetValues("Set-Cookie", out var values)
            ? values.FirstOrDefault(v => v.StartsWith(WebBookings.CookieName + "=", StringComparison.Ordinal))?.Split(';')[0]
            : null;
        return (response.StatusCode, await response.Content.ReadAsStringAsync(), set);
    }

    [Fact]
    public async Task An_anonymous_visitor_holds_a_time_and_another_cannot_have_it()
    {
        await using var host = await StartAsync();
        var first = await GetAsync(host, "/hold?hour=10");
        Assert.Equal(HttpStatusCode.NoContent, first.Status);
        Assert.NotNull(first.Cookie);

        Assert.Equal("[10,11,12]", (await GetAsync(host, "/times", first.Cookie)).Body);
        var other = await GetAsync(host, "/times");
        Assert.Equal("[11,12]", other.Body);
        Assert.Equal(HttpStatusCode.Conflict, (await GetAsync(host, "/hold?hour=10", other.Cookie)).Status);

        // Holding another lets go of the first.
        Assert.Equal(HttpStatusCode.NoContent, (await GetAsync(host, "/hold?hour=11", first.Cookie)).Status);
        Assert.Equal("[10,12]", (await GetAsync(host, "/times", other.Cookie)).Body);
    }

    [Fact]
    public async Task Forgetting_the_cookie_does_not_hold_the_whole_calendar()
    {
        await using var host = await StartAsync(new WebBookingLimits { MaxHoldsPerSource = 2 });
        Assert.Equal(HttpStatusCode.NoContent, (await GetAsync(host, "/hold?hour=10")).Status);
        Assert.Equal(HttpStatusCode.NoContent, (await GetAsync(host, "/hold?hour=11")).Status);
        var third = await GetAsync(host, "/hold?hour=12");
        Assert.Equal(HttpStatusCode.Conflict, third.Status);
        Assert.Contains(WebBookingErrorCodes.TooMany, third.Body, StringComparison.Ordinal);
    }

    [Fact]
    public async Task What_depends_on_the_visitor_is_never_cached()
    {
        await using var host = await StartAsync();
        var first = await GetAsync(host, "/hold?hour=10");
        Assert.Equal("[10,11,12]", (await GetAsync(host, "/cached-times", first.Cookie)).Body);
        Assert.Equal("[11,12]", (await GetAsync(host, "/cached-times")).Body);

        using var response = await host.Client.GetAsync("/cached-times");
        Assert.True(response.Headers.CacheControl is { NoStore: true, Private: true });
    }

    [Fact]
    public async Task Only_who_booked_a_time_can_cancel_it()
    {
        await using var host = await StartAsync();
        var first = await GetAsync(host, "/book");
        Assert.Equal(HttpStatusCode.NoContent, first.Status);
        Assert.Equal(HttpStatusCode.NoContent, (await GetAsync(host, "/book", first.Cookie)).Status);
        Assert.Equal("no", (await GetAsync(host, "/cancel")).Body);
        Assert.Equal("yes", (await GetAsync(host, "/cancel", first.Cookie)).Body);
    }

    [Fact]
    public async Task Each_tenant_has_its_own_times()
    {
        await using var host = await StartAsync();
        Assert.Equal(HttpStatusCode.NoContent, (await GetAsync(host, "/book", tenant: "north")).Status);
        Assert.Equal(HttpStatusCode.NoContent, (await GetAsync(host, "/book", tenant: "south")).Status);
        Assert.Equal(HttpStatusCode.Conflict, (await GetAsync(host, "/book", tenant: "north")).Status);
        Assert.Equal("[10,11,12]", (await GetAsync(host, "/times")).Body);
    }

    [Fact]
    public async Task The_addresses_of_one_IPv6_network_count_as_one()
    {
        await using var host = await StartAsync(new WebBookingLimits { MaxHoldsPerSource = 1 }, BehindProxy);
        Assert.Equal(HttpStatusCode.NoContent, (await GetAsync(host, "/hold?hour=10", from: "2001:db8:1:1::1")).Status);
        Assert.Equal(HttpStatusCode.Conflict, (await GetAsync(host, "/hold?hour=11", from: "2001:db8:1:1::2")).Status);
        Assert.Equal(HttpStatusCode.NoContent, (await GetAsync(host, "/hold?hour=11", from: "2001:db8:1:2::1")).Status);
    }

    [Fact]
    public async Task A_signed_in_user_counts_as_one_wherever_they_are()
    {
        await using var host = await StartAsync(new WebBookingLimits { MaxHoldsPerSource = 1 }, BehindProxy);
        using var client = new HttpClient(new HttpClientHandler { UseCookies = false }) { BaseAddress = host.Client.BaseAddress };
        var signedIn = await client.GetAsync("/signin?user=ada");
        var session = string.Join("; ", signedIn.Headers.GetValues("Set-Cookie").Select(v => v.Split(';')[0]));

        Assert.Equal(HttpStatusCode.NoContent, (await GetAsync(host, "/hold?hour=10", session, from: "203.0.113.1")).Status);
        Assert.Equal(HttpStatusCode.Conflict, (await GetAsync(host, "/hold?hour=11", session, from: "203.0.113.2")).Status);
        // Somebody else at the first address is not that user.
        Assert.Equal(HttpStatusCode.NoContent, (await GetAsync(host, "/hold?hour=11", from: "203.0.113.1")).Status);
    }
}
