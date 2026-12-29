using System.Globalization;
using System.Security.Cryptography;
using System.Text.Json;
using CL.WebLogic.Booking.Services;
using CL.WebLogic.Realtime.Models;
using CL.WebLogic.Realtime.Services;
using CL.WebLogic.Results;
using CL.WebLogic.Routing;
using CL.WebLogic.Routing.Services;
using CL.WebLogic.Runtime.Models;
using Showcase.Forms;
using Showcase.House;
using Showcase.Welcome;

namespace Showcase.Pages;

/// <summary>The welcome guide and the small questions it asks while somebody fills it in. The form decides in the end.</summary>
public sealed class WelcomePages : IWebContributor
{
    private const string Template = "templates/welcome";
    private static readonly Dictionary<string, string> Slips = new(StringComparer.OrdinalIgnoreCase)
    {
        ["gmial.com"] = "gmail.com", ["gmai.com"] = "gmail.com", ["gmail.con"] = "gmail.com", ["hotmial.com"] = "hotmail.com", ["hotmail.con"] = "hotmail.com", ["outlok.com"] = "outlook.com", ["yaho.com"] = "yahoo.com"
    };

    private readonly ShopNames _names;
    private readonly CallTimes _times;
    private readonly WebBookings _bookings;
    private readonly WebRealtimeHub _hub;

    /// <summary>Creates the contributor.</summary>
    public WelcomePages(ShopNames names, CallTimes times, WebBookings bookings, WebRealtimeHub hub)
    {
        _names = names;
        _times = times;
        _bookings = bookings;
        _hub = hub;
    }

    /// <inheritdoc/>
    public Task ContributeAsync(WebContributionBuilder builder, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(builder);
        builder.MapPage("/welcome", (r, _) =>
        {
            _bookings.Visitor(r); // the cookie is there before the calendar asks
            return ValueTask.FromResult<WebResult>(WebResult.Page(Template, null, PageMeta.Title("Welcome")));
        }).AllowAnonymous();
        builder.MapPage("/welcome", SendAsync, "POST").AllowAnonymous().WithRateLimit("forms");
        builder.MapPage("/welcome/done", (r, _) => ValueTask.FromResult<WebResult>(WebResult.Page("templates/welcome-done", new { Name = r.GetQuery("name"), Shop = r.GetQuery("shop") }, PageMeta.Title("Welcome aboard")))).AllowAnonymous();
        builder.MapApi("/welcome/check", (r, _) => ValueTask.FromResult<WebResult>(Check(r.GetQuery("field"), r.GetQuery("value") ?? ""))).AllowAnonymous();
        builder.MapApi("/welcome/postcode", (r, _) => ValueTask.FromResult<WebResult>(Postcodes.Find(r.GetQuery(nameof(WelcomeForm.Postcode))) is { } city
            ? WebResult.Json(new { ok = true, values = new { City = city }, message = city })
            : WebResult.Json(new { ok = true, message = "We do not know this postcode. Please write the city yourself." }))).AllowAnonymous();
        builder.MapApi("/welcome/times", TimesAsync).AllowAnonymous();
        builder.MapApi("/welcome/hold", HoldAsync, "POST").AllowAnonymous().WithRateLimit("forms").WithBodyLimit(512);
        return Task.CompletedTask;
    }

    private JsonResult Check(string? field, string value)
    {
        value = value.Length > 120 ? value[..120] : value;
        if (field == nameof(WelcomeForm.ShopName))
            return _names.IsFree(value)
                ? WebResult.Json(new { ok = true, message = $"“{value.Trim()}” is free." })
                : WebResult.Json(new { ok = false, message = $"“{value.Trim()}” is taken. How about one of these?", suggestions = _names.Suggest(value, null) });
        if (field == nameof(WelcomeForm.Email) && value.Split('@') is [var person, var domain] && Slips.TryGetValue(domain, out var meant))
            return WebResult.Json(new { ok = false, message = $"Did you mean {meant}?", suggestions = new[] { $"{person}@{meant}" } });
        return WebResult.Json(new { ok = true });
    }

    private async ValueTask<WebResult> TimesAsync(WebRequestContext request, CancellationToken cancellationToken)
    {
        if (DateOnly.TryParseExact(request.GetQuery("day"), "yyyy-MM-dd", CultureInfo.InvariantCulture, DateTimeStyles.None, out var day))
        {
            var free = await _bookings.FreeAsync(request, _times.Offered(day), cancellationToken).ConfigureAwait(false);
            return WebResult.Json(new { times = free.Select(t => t.Start.ToString("HH:mm", CultureInfo.InvariantCulture)) });
        }
        if (!DateOnly.TryParseExact(request.GetQuery("month") + "-01", "yyyy-MM-dd", CultureInfo.InvariantCulture, DateTimeStyles.None, out var month))
            return WebResult.Problem(400, "Which month?");
        // How many times each day has left; full days are left out.
        var open = await _bookings.FreeAsync(request, _times.Month(month.Year, month.Month), cancellationToken).ConfigureAwait(false);
        return WebResult.Json(new { days = open.GroupBy(t => t.Start.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture)).ToDictionary(g => g.Key, g => g.Count()) });
    }

    private async ValueTask<WebResult> HoldAsync(WebRequestContext request, CancellationToken cancellationToken)
    {
        var body = await request.BindJsonAsync<Slot>(cancellationToken).ConfigureAwait(false);
        if (!body.IsValid)
            return body.ToProblem();
        if (body.Model is not { Day: { } day, Time: { } time })
            return WebResult.Problem(400, "Which time?");
        if (_times.Find(day, time) is not { } offered)
            return WebResult.Problem(409, "Taken", "That time is not free. Choose another one.");
        var held = await _bookings.HoldAsync(request, offered, cancellationToken).ConfigureAwait(false);
        if (held.IsFailure)
            return WebResult.Problem(WebErrorStatus.For(held.Error), "Taken", WebErrorStatus.Detail(held.Error));
        await TellAsync(cancellationToken).ConfigureAwait(false);
        return WebResult.NoContent();
    }

    private sealed record Slot(DateOnly? Day, TimeOnly? Time);

    private async ValueTask<WebResult> SendAsync(WebRequestContext request, CancellationToken cancellationToken)
    {
        var submission = await request.Forms.BindAsync<WelcomeForm>(cancellationToken).ConfigureAwait(false);
        var form = submission.Model;
        if (submission.IsValid && !_names.IsFree(form.ShopName!))
            submission.AddError(nameof(WelcomeForm.ShopName), "Somebody has just taken this name. Choose another one.");
        if (submission.IsValid)
        {
            if (_times.Find(form.CallOn!.Value, form.CallAt!.Value) is not { } offered)
                submission.AddError(nameof(WelcomeForm.CallAt), "That time is not free. Choose another one.");
            else if (await _bookings.BookAsync(request, offered, cancellationToken).ConfigureAwait(false) is { IsFailure: true } refused)
                submission.AddError(nameof(WelcomeForm.CallAt), WebErrorStatus.Detail(refused.Error));
        }
        if (!submission.IsValid)
            return submission.Invalid(submission.Rejected ? null : "Please look at this answer again.", Template); // a rejected form says why itself
        _names.Take(form.ShopName!);
        await TellAsync(cancellationToken).ConfigureAwait(false);
        return FormResult.Success(null, $"/welcome/done?name={Uri.EscapeDataString(form.FirstName!)}&shop={Uri.EscapeDataString(form.ShopName!)}");
    }

    /// <summary>Every open calendar loads its free times again.</summary>
    private Task TellAsync(CancellationToken cancellationToken) =>
        _hub.PublishAsync(SmartHouse.LiveEvent, new { callTimes = RandomNumberGenerator.GetInt32(int.MaxValue) }, WebRealtimeAudience.Public, cancellationToken: cancellationToken);
}
