namespace CL.WebLogic.Grids.Models;

/// <summary>A range of days; both ends are included and at least one is there.</summary>
public sealed record WebGridDateFilter : WebGridFilter
{
    internal WebGridDateFilter(string column, DateOnly? from, DateOnly? to) : base(column) => (From, To) = (from, to);

    /// <summary>The first day wanted, or null for no beginning.</summary>
    public DateOnly? From { get; }

    /// <summary>The last day wanted (the whole day), or null for no end.</summary>
    public DateOnly? To { get; }
}
