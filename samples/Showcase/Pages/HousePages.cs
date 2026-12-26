using System.Globalization;
using System.Text.Json;
using CL.WebLogic.Results;
using CL.WebLogic.Routing;
using CL.WebLogic.Routing.Services;
using CL.WebLogic.Runtime.Models;
using Showcase.Application;
using Showcase.House;

namespace Showcase.Pages;

/// <summary>The smart home: one page of widgets, one address that takes every control.</summary>
public sealed class HousePages : IWebContributor
{
    private static readonly WidgetPlace[] Widgets =
        [new("climate"), new("light"), new("scenes"), new("devices", Wide: true), new("air"), new("energy", Wide: true), new("shades"), new("doors"), new("sensors"), new("weather"), new("meters"),
         new("limits"), new("door"), new("music"), new("water"), new("plan", Wide: true), new("camera", Closed: true)];

    private readonly SmartHouse _house;
    private readonly JsonFile<HouseState> _file;
    private readonly HouseSimulation _simulation;

    /// <summary>Creates the contributor.</summary>
    public HousePages(SmartHouse house, JsonFile<HouseState> file, HouseSimulation simulation)
    {
        _house = house;
        _file = file;
        _simulation = simulation;
    }

    /// <inheritdoc/>
    public Task ContributeAsync(WebContributionBuilder builder, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(builder);
        builder.MapPage("/home", ShowAsync).AllowAnonymous();
        builder.MapApi("/home", SetAsync, "POST").AllowAnonymous().WithBodyLimit(1024);
        builder.MapApi("/home/device", OrderAsync, "POST").AllowAnonymous().WithBodyLimit(1024);
        builder.MapApi("/home/door", async (_, ct) =>
        {
            var locked = !(bool)(await _house.ReadAsync(ct).ConfigureAwait(false))["locked"];
            await _house.SetAsync(new Dictionary<string, object> { ["locked"] = locked }, ct).ConfigureAwait(false);
            return WebResult.Commands(WebCommand.Toast(locked ? "The front door is locked." : "The front door is open.", locked ? "success" : "warning"));
        }, "POST").AllowAnonymous().WithRateLimit("forms");
        builder.MapApi("/home/board", ArrangeAsync, "POST").AllowAnonymous().WithBodyLimit(4096);
        return Task.CompletedTask;
    }

    private async ValueTask<WebResult> ShowAsync(WebRequestContext request, CancellationToken cancellationToken)
    {
        var values = await _house.ReadAsync(cancellationToken).ConfigureAwait(false);
        var board = await _file.ReadAsync(state => state.Board.ToList(), cancellationToken).ConfigureAwait(false);
        // Widgets that are new since the board was arranged come last.
        var places = board.Where(p => Widgets.Any(w => w.Id == p.Id)).Concat(Widgets.Where(w => board.TrueForAll(p => p.Id != w.Id)));
        return WebResult.Page("templates/home", new
        {
            Is = values.ToDictionary(v => v.Key, v => v.Value is double number ? number.ToString(CultureInfo.InvariantCulture) : v.Value),
            Board = places.ToList(),
            Modes = Options("mode", ("off", "Off", "power", ""), ("eco", "Eco", "leaf", "success"), ("home", "Home", "home", ""), ("boost", "Boost", "flame", "danger")),
            Scenes = Options("scene", ("morning", "Morning", "sun", ""), ("day", "Day", "cloud", ""), ("evening", "Evening", "bulb", ""), ("night", "Night", "moon", ""), ("away", "Away", "away", "warning")),
            Hours = Enumerable.Range(0, 24).Select(h => new { Hour = h, On = h is (>= 6 and < 9) or (>= 16 and < 23) }).ToList()
        }, PageMeta.Title("Smart home"));

        List<object> Options(string name, params (string Value, string Text, string Icon, string Tone)[] options) =>
            [.. options.Select(o => (object)new { o.Value, o.Text, o.Icon, o.Tone, Chosen = Equals(values[name], o.Value) })];
    }

    /// <summary>What a control sends when it changes: { "target": 21.5 }. Only known names with fitting values are taken.</summary>
    private async ValueTask<WebResult> SetAsync(WebRequestContext request, CancellationToken cancellationToken)
    {
        var body = await request.BindJsonAsync<Dictionary<string, JsonElement>>(cancellationToken).ConfigureAwait(false);
        if (!body.IsValid)
            return body.ToProblem();
        var sent = body.Model!;
        var changes = new Dictionary<string, object>();
        foreach (var (name, value) in sent)
            if (HouseControl.All.TryGetValue(name, out var control) && control.Accept(value) is { } accepted)
                changes[name] = accepted;
        // The lock has its own address: it must not change with a slip of the finger.
        if (changes.Count == 0 || changes.Count != sent.Count || changes.ContainsKey("locked"))
            return WebResult.Problem(400, "The house does not know that.");
        await _house.SetAsync(changes, cancellationToken).ConfigureAwait(false);
        return WebResult.NoContent();
    }

    /// <summary>
    /// For devices that take their time: the order is taken at once, and the page waits for the device itself, whose answer
    /// comes as a live value (data-wui-wait="live").
    /// </summary>
    private async ValueTask<WebResult> OrderAsync(WebRequestContext request, CancellationToken cancellationToken)
    {
        var body = await request.BindJsonAsync<Dictionary<string, JsonElement>>(cancellationToken).ConfigureAwait(false);
        if (!body.IsValid)
            return body.ToProblem();
        var sent = body.Model!;
        if (sent.Count != 1 || !HouseControl.All.TryGetValue(sent.Single().Key, out var control) || control.Start is not bool || control.Name == "locked"
            || control.Accept(sent.Single().Value) is not { } value)
            return WebResult.Problem(400, "The house does not know that.");
        return _simulation.Order(control.Name, value) ? WebResult.Status(202) : WebResult.Problem(503, "The house is busy. Try again.");
    }

    private async ValueTask<WebResult> ArrangeAsync(WebRequestContext request, CancellationToken cancellationToken)
    {
        var body = await request.BindJsonAsync<List<WidgetPlace?>>(cancellationToken).ConfigureAwait(false);
        if (!body.IsValid)
            return body.ToProblem();
        var board = body.Model!.OfType<WidgetPlace>().ToList(); // "null" is JSON too
        if (body.Model!.Count != Widgets.Length || board.Count != Widgets.Length || board.Select(p => p.Id).Distinct().Count() != board.Count || board.Exists(p => !Widgets.Any(w => w.Id == p.Id)))
            return WebResult.Problem(400, "That is not this board.");
        await _file.ChangeAsync(state => state.Board = board, cancellationToken).ConfigureAwait(false);
        return WebResult.NoContent();
    }
}
