using System.Threading.Channels;

namespace Showcase.House;

/// <summary>Plays the sensors of a house nobody has. A real site passes on what its devices report instead.</summary>
public sealed class HouseSimulation : BackgroundService
{
    private static readonly string[] Lights = ["lamp", "kitchen", "hall", "garden"];
    private static readonly TimeSpan Beat = TimeSpan.FromSeconds(2);
    private const string OutOfReach = "garden";
    private readonly Channel<(string Name, object Value)> _orders = Channel.CreateBounded<(string, object)>(new BoundedChannelOptions(50) { FullMode = BoundedChannelFullMode.DropWrite });
    private readonly SmartHouse _house;
    private readonly TimeProvider _time;

    /// <summary>Creates the simulation.</summary>
    public HouseSimulation(SmartHouse house, TimeProvider time)
    {
        _house = house;
        _time = time;
    }

    /// <summary>What the sensors say at first.</summary>
    public static IReadOnlyDictionary<string, object> Start { get; } = new Dictionary<string, object>
    {
        ["temp"] = 20.4, ["humidity"] = 46.0, ["co2"] = 640.0, ["outside"] = 6.5,
        ["solar"] = 1.8, ["use"] = 1.1, ["grid"] = 0.0, ["charge"] = 72.0, ["tank"] = 63.0, ["today"] = 7.4, ["song"] = 38.0
    };

    /// <summary>Gives a device an order; it answers in its own time. False when too many are waiting.</summary>
    public bool Order(string name, object value) => _orders.Writer.TryWrite((name, value));

    /// <inheritdoc/>
    protected override Task ExecuteAsync(CancellationToken stoppingToken) => Task.WhenAll(MeasureAsync(stoppingToken), AnswerAsync(stoppingToken));

    /// <summary>Plays the devices: each takes about a second, and the garden lamp is out of reach.</summary>
    private async Task AnswerAsync(CancellationToken stoppingToken)
    {
        try
        {
            await foreach (var (name, value) in _orders.Reader.ReadAllAsync(stoppingToken).ConfigureAwait(false))
            {
                await Task.Delay(TimeSpan.FromMilliseconds(900), _time, stoppingToken).ConfigureAwait(false);
                if (name != OutOfReach)
                    await _house.SetAsync(new Dictionary<string, object> { [name] = value }, stoppingToken).ConfigureAwait(false);
            }
        }
        catch (OperationCanceledException) when (stoppingToken.IsCancellationRequested)
        {
            // The site stops.
        }
    }

    private async Task MeasureAsync(CancellationToken stoppingToken)
    {
        using var timer = new PeriodicTimer(Beat, _time);
        try
        {
            while (await timer.WaitForNextTickAsync(stoppingToken).ConfigureAwait(false))
                if (_house.IsWatched)
                    await _house.PublishAsync(Next(await _house.ReadAsync(stoppingToken).ConfigureAwait(false)), stoppingToken).ConfigureAwait(false);
        }
        catch (OperationCanceledException) when (stoppingToken.IsCancellationRequested)
        {
            // The site stops.
        }
    }

    private static Dictionary<string, object> Next(IReadOnlyDictionary<string, object> now)
    {
        bool On(string name) => (bool)now[name];
        double Is(string name) => (double)now[name];
        var heating = (string)now["mode"] != "off" && Is("temp") < Is("target");
        var solar = Move(Is("solar"), 0.25, 0.2, 4.2);
        var lights = Lights.Count(On) * 0.06;
        var use = Math.Round(0.35 + lights + (heating ? 1.4 : 0) + (On("coffee") ? 0.9 : 0) + (On("fan") ? 0.05 : 0) + Noise(0.08), 2);
        var left = solar - use;
        var charge = Math.Clamp(Is("charge") + left * 0.12, 5, 100);
        return new Dictionary<string, object>
        {
            ["temp"] = Math.Round(Math.Clamp(Is("temp") + (heating ? 0.12 : -0.05) + Noise(0.04), 12, 28), 1),
            ["humidity"] = Move(Is("humidity"), 0.6, 30, 70),
            ["co2"] = Math.Round(Math.Clamp(Is("co2") + (On("fan") ? -14 : 5) + Noise(9), 420, 1500)),
            ["outside"] = Move(Is("outside"), 0.1, -5, 14),
            ["solar"] = solar,
            ["use"] = use,
            ["grid"] = Math.Round(charge is >= 100 or <= 5 ? -left : 0, 2),
            ["charge"] = Math.Round(charge, 1),
            ["tank"] = Move(Is("tank"), 0.3, 20, 100),
            ["today"] = Math.Round(Is("today") + use / 1800, 3),
            ["song"] = On("playing") ? (Is("song") + 1) % 100 : Is("song")
        };
    }

    private static double Move(double value, double step, double min, double max) => Math.Round(Math.Clamp(value + Noise(step), min, max), 1);

    private static double Noise(double size) => (Random.Shared.NextDouble() - 0.5) * 2 * size;
}
