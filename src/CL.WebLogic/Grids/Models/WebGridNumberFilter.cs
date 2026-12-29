namespace CL.WebLogic.Grids.Models;

/// <summary>A number range; both ends are included and at least one is there.</summary>
public sealed record WebGridNumberFilter : WebGridFilter
{
    internal WebGridNumberFilter(string column, decimal? min, decimal? max) : base(column) => (Min, Max) = (min, max);

    /// <summary>The smallest value wanted, or null for no lower end.</summary>
    public decimal? Min { get; }

    /// <summary>The largest value wanted, or null for no upper end.</summary>
    public decimal? Max { get; }
}
