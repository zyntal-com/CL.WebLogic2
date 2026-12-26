using System.Globalization;
using System.Security.Cryptography;
using System.Text.Json;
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
    private const string VisitorCookie = "welcome_visitor";
    private static readonly Dictionary<string, string> Slips = new(StringComparer.OrdinalIgnoreCase)
    {
        ["gmial.com"] = "gmail.com", ["gmai.com"] = "gmail.com", ["gmail.con"] = "gmail.com", ["hotmial.com"] = "hotmail.com", ["hotmail.con"] = "hotmail.com", ["outlok.com"] = "outlook.com", ["yaho.com"] = "yahoo.com"
    };

    private readonly ShopNames _names;
    private readonly CallTimes _times;
    private readonly WebRealtimeHub _hub;

    /// <summary>Creates the contributor.</summary>
    public WelcomePages(ShopNames names, CallTimes times, WebRealtimeHub hub)
    {
        _names = names;
        _times = times;
        _hub = hub;
    }

    /// <inheritdoc/>
    public Task ContributeAsync(WebContributionBuilder builder, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(builder);
        builder.MapPage("/welcome", (r, _) =>
        {
            Visitor(r);
            return ValueTask.FromResult<WebResult>(WebResult.Page(Template, null, PageMeta.Title("Welcome")));
        }).AllowAnonymous();
        builder.MapPage("/welcome", SendAsync, "POST").AllowAnonymous().WithRateLimit("forms");
        builder.MapPage("/welcome/done", (r, _) => ValueTask.FromResult<WebResult>(WebResult.Page("templates/welcome-done", new { Name = r.GetQuery("name"), Shop = r.GetQuery("shop") }, PageMeta.Title("Welcome aboard")))).AllowAnonymous();
        builder.MapApi("/welcome/check", (r, _) => ValueTask.FromResult<WebResult>(Check(r.GetQuery("field"), r.GetQuery("value") ?? ""))).AllowAnonymous();
        builder.MapApi("/welcome/postcode", (r, _) => ValueTask.FromResult<WebResult>(Postcodes.Find(r.GetQuery(nameof(WelcomeForm.Postcode))) is { } city
            ? WebResult.Json(new { ok = true, values = new { City = city }, message = city })
            : WebResult.Json(new { ok = true, message = "We do not know this postcode. Please write the city yourself." }))).AllowAnonymous();
        builder.MapApi("/welcome/times", (r, _) => ValueTask.FromResult(Times(r))).AllowAnonymous();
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

    private WebResult Times(WebRequestContext request)
    {
        var who = Visitor(request);
        if (DateOnly.TryParseExact(request.GetQuery("day"), "yyyy-MM-dd", CultureInfo.InvariantCulture, DateTimeStyles.None, out var day))
            return WebResult.Json(new { times = _times.Free(day, who).Select(t => t.ToString("HH:mm", CultureInfo.InvariantCulture)) });
        return DateOnly.TryParseExact(request.GetQuery("month") + "-01", "yyyy-MM-dd", CultureInfo.InvariantCulture, DateTimeStyles.None, out var month)
            ? WebResult.Json(new { days = _times.Month(month.Year, month.Month, who) })
            : WebResult.Problem(400, "Which month?");
    }

    private async ValueTask<WebResult> HoldAsync(WebRequestContext request, CancellationToken cancellationToken)
    {
        var body = await request.BindJsonAsync<Slot>(cancellationToken).ConfigureAwait(false);
        if (!body.IsValid)
            return body.ToProblem();
        if (body.Model is not { Day: { } day, Time: { } time })
            return WebResult.Problem(400, "Which time?");
        if (!_times.Hold(day, time, Visitor(request)))
            return WebResult.Problem(409, "Taken", "That time has just been taken. Choose another one.");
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
        if (submission.IsValid && !_times.Hold(form.CallOn!.Value, form.CallAt!.Value, Visitor(request), forGood: true))
            submission.AddError(nameof(WelcomeForm.CallAt), "That time has just been taken. Choose another one.");
        if (!submission.IsValid)
            return submission.Invalid(submission.Rejected ? null : "Please look at this answer again.", Template); // a rejected form says why itself
        _names.Take(form.ShopName!);
        await TellAsync(cancellationToken).ConfigureAwait(false);
        return FormResult.Success(null, $"/welcome/done?name={Uri.EscapeDataString(form.FirstName!)}&shop={Uri.EscapeDataString(form.ShopName!)}");
    }

    /// <summary>Every open calendar loads its free times again.</summary>
    private Task TellAsync(CancellationToken cancellationToken) =>
        _hub.PublishAsync(SmartHouse.LiveEvent, new { callTimes = RandomNumberGenerator.GetInt32(int.MaxValue) }, WebRealtimeAudience.Public, cancellationToken: cancellationToken);

    /// <summary>Knows a visitor again without knowing who it is, so a time can be held.</summary>
    private static string Visitor(WebRequestContext request)
    {
        if (request.GetCookie(VisitorCookie) is { Length: 32 } known && known.All(char.IsAsciiHexDigitLower))
            return known;
        var made = Convert.ToHexStringLower(RandomNumberGenerator.GetBytes(16));
        request.HttpContext.Response.Cookies.Append(VisitorCookie, made, new CookieOptions { HttpOnly = true, IsEssential = true, SameSite = SameSiteMode.Lax, Secure = request.IsHttps, MaxAge = TimeSpan.FromDays(1) });
        return made;
    }
}
