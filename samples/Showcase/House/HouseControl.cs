using System.Globalization;
using System.Text.Json;

namespace Showcase.House;

/// <summary>Something in the house that can be set, and which values it takes. Nothing else is accepted from a browser.</summary>
/// <param name="Name">The name in the page and in live messages.</param>
/// <param name="Start">The value of a new house: true/false, a number, or one of <paramref name="Choices"/>.</param>
/// <param name="Min">The lowest number.</param>
/// <param name="Max">The highest number.</param>
/// <param name="Choices">The words it takes.</param>
public sealed record HouseControl(string Name, object Start, double Min = 0, double Max = 100, string[]? Choices = null)
{
    /// <summary>Everything that can be set.</summary>
    public static IReadOnlyDictionary<string, HouseControl> All { get; } = new HouseControl[]
    {
        new("target", 21.0, 10, 28),
        new("mode", "home", Choices: ["off", "eco", "home", "boost"]),
        new("scene", "evening", Choices: ["morning", "day", "evening", "night", "away"]),
        new("lamp", true), new("kitchen", false), new("hall", true), new("garden", false),
        new("fan", false), new("coffee", false), new("plug", true),
        new("dim", 60.0), new("warmth", 2900.0, 2200, 6500), new("hue", 28.0, 0, 360),
        new("blinds", 40.0), new("locked", true),
        new("shutter", 60.0), new("curtain", 45.0), new("awning", 0.0), new("garage", 0.0), new("gate", 0.0), new("window", 0.0), new("valve", 100.0),
        new("heat", 20.0, 10, 30), new("cool", 25.0, 10, 30),
        new("playing", true), new("volume", 35.0)
    }.ToDictionary(c => c.Name, StringComparer.Ordinal);

    /// <summary>The value sent by a browser, or null when this control does not take it.</summary>
    public object? Accept(JsonElement sent) => Start switch
    {
        bool when sent.ValueKind is JsonValueKind.True or JsonValueKind.False => sent.GetBoolean(),
        double when sent.ValueKind == JsonValueKind.Number && sent.TryGetDouble(out var number) && number >= Min && number <= Max => Math.Round(number, 1),
        string when sent.ValueKind == JsonValueKind.String && Choices!.Contains(sent.GetString()) => sent.GetString(),
        _ => null
    };

    /// <summary>The kept text as a value.</summary>
    public object Parse(string? kept) => Start switch
    {
        bool when bool.TryParse(kept, out var on) => on,
        double when double.TryParse(kept, NumberStyles.Float, CultureInfo.InvariantCulture, out var number) && number >= Min && number <= Max => number,
        string when kept is not null && Choices!.Contains(kept) => kept,
        _ => Start
    };
}
