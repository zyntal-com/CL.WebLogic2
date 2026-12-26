using Showcase.Orders;

namespace Showcase.Welcome;

/// <summary>Which shop names are free, and what to offer instead of one that is taken.</summary>
public sealed class ShopNames
{
    private const int MostRemembered = 500;
    private readonly HashSet<string> _taken = new(["Harbour", "North Quay", "The Anchor", .. ShopSeed.Customers], StringComparer.OrdinalIgnoreCase);
    private readonly Lock _lock = new();

    /// <summary>True when nobody has it.</summary>
    public bool IsFree(string name)
    {
        lock (_lock)
            return !_taken.Contains(name.Trim());
    }

    /// <summary>Takes the name; false when somebody else has it.</summary>
    public bool Take(string name)
    {
        lock (_lock)
            return _taken.Count < MostRemembered && _taken.Add(name.Trim());
    }

    /// <summary>Free names close to a taken one.</summary>
    public IReadOnlyList<string> Suggest(string name, string? city)
    {
        name = name.Trim();
        IEnumerable<string> ideas = [$"{name} & Co", $"The {name} Shop", $"{name} {(string.IsNullOrWhiteSpace(city) ? "Denmark" : city.Trim())}", $"New {name}", $"{name} 2"];
        return [.. ideas.Where(IsFree).Take(3)];
    }
}
