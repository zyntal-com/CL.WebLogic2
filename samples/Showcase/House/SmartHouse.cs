using System.Globalization;
using CL.WebLogic.Realtime.Models;
using CL.WebLogic.Realtime.Services;
using Showcase.Application;

namespace Showcase.House;

/// <summary>
/// The house: what people set, and what it measures. Every change goes out as one realtime event, "wui.live", with names and
/// values; every element on every open page with data-wui-live="name" follows it.
/// </summary>
public sealed class SmartHouse
{
    /// <summary>The event WebLogic.UIKit listens to.</summary>
    public const string LiveEvent = "wui.live";

    private readonly Dictionary<string, object> _values = new(StringComparer.Ordinal);
    private readonly Lock _lock = new();
    private readonly JsonFile<HouseState> _file;
    private readonly WebRealtimeHub _hub;
    private bool _loaded;

    /// <summary>Creates the house.</summary>
    public SmartHouse(JsonFile<HouseState> file, WebRealtimeHub hub)
    {
        _file = file;
        _hub = hub;
    }

    /// <summary>True when somebody is looking.</summary>
    public bool IsWatched => _hub.ConnectionCount > 0;

    /// <summary>All values now.</summary>
    public async Task<IReadOnlyDictionary<string, object>> ReadAsync(CancellationToken cancellationToken)
    {
        await LoadAsync(cancellationToken).ConfigureAwait(false);
        lock (_lock)
            return new Dictionary<string, object>(_values, StringComparer.Ordinal);
    }

    /// <summary>Somebody set something. A scene sets several things at once.</summary>
    public async Task SetAsync(IReadOnlyDictionary<string, object> changes, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(changes);
        await LoadAsync(cancellationToken).ConfigureAwait(false);
        var all = new Dictionary<string, object>(changes, StringComparer.Ordinal);
        if (changes.TryGetValue("scene", out var scene))
            foreach (var (name, value) in Scene((string)scene))
                all.TryAdd(name, value);
        await _file.ChangeAsync(state =>
        {
            foreach (var (name, value) in all)
                state.Values[name] = Convert.ToString(value, CultureInfo.InvariantCulture)!;
            return true;
        }, cancellationToken).ConfigureAwait(false);
        await PublishAsync(all, cancellationToken).ConfigureAwait(false);
    }

    /// <summary>New values, from people or from the sensors: remembered and sent to everyone who is looking.</summary>
    public async Task PublishAsync(IReadOnlyDictionary<string, object> values, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(values);
        lock (_lock)
            foreach (var (name, value) in values)
                _values[name] = value;
        await _hub.PublishAsync(LiveEvent, values, WebRealtimeAudience.Public, cancellationToken: cancellationToken).ConfigureAwait(false);
    }

    private static Dictionary<string, object> Scene(string name) => name switch
    {
        "morning" => new() { ["lamp"] = true, ["kitchen"] = true, ["coffee"] = true, ["dim"] = 80.0, ["warmth"] = 4000.0, ["blinds"] = 100.0, ["target"] = 21.0 },
        "day" => new() { ["lamp"] = false, ["kitchen"] = false, ["hall"] = false, ["garden"] = false, ["blinds"] = 100.0, ["target"] = 20.0 },
        "evening" => new() { ["lamp"] = true, ["hall"] = true, ["dim"] = 55.0, ["warmth"] = 2700.0, ["blinds"] = 20.0, ["target"] = 21.5 },
        "night" => new() { ["lamp"] = false, ["kitchen"] = false, ["hall"] = false, ["playing"] = false, ["blinds"] = 0.0, ["target"] = 17.0, ["locked"] = true },
        _ => new() { ["lamp"] = false, ["kitchen"] = false, ["hall"] = false, ["fan"] = false, ["coffee"] = false, ["playing"] = false, ["target"] = 15.0, ["locked"] = true }
    };

    private async Task LoadAsync(CancellationToken cancellationToken)
    {
        lock (_lock)
            if (_loaded)
                return;
        var kept = await _file.ReadAsync(state => new Dictionary<string, string>(state.Values), cancellationToken).ConfigureAwait(false);
        lock (_lock)
        {
            if (_loaded)
                return;
            foreach (var control in HouseControl.All.Values)
                _values[control.Name] = control.Parse(kept.GetValueOrDefault(control.Name));
            foreach (var (name, value) in HouseSimulation.Start)
                _values.TryAdd(name, value);
            _loaded = true;
        }
    }
}
