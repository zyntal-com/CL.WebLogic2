namespace CL.WebLogic.Grids.Models;

/// <summary>"The column is one of these".</summary>
public sealed record WebGridChoiceFilter : WebGridFilter
{
    internal WebGridChoiceFilter(string column, IReadOnlyList<string> values) : base(column) => Values = values;

    /// <summary>One or more of the values the server listed for the column, spelled as it listed them, each once.</summary>
    public IReadOnlyList<string> Values { get; }
}
