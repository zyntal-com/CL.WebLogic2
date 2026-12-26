namespace Showcase.House;

/// <summary>What is kept: how people left the house, and how the board looks.</summary>
public sealed class HouseState
{
    /// <summary>The controls people use, by name. Sensors are not kept.</summary>
    public Dictionary<string, string> Values { get; set; } = [];

    /// <summary>The widgets in order.</summary>
    public List<WidgetPlace> Board { get; set; } = [];
}
