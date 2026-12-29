namespace CL.WebLogic.Grids.Models;

/// <summary>"The column contains this text".</summary>
public sealed record WebGridTextFilter : WebGridFilter
{
    internal WebGridTextFilter(string column, string text) : base(column) => Text = text;

    /// <summary>
    /// The text, trimmed, without control characters, at most <see cref="WebGridRules.MaxTextLength"/> long and never
    /// empty. In SQL, pass it as a parameter and escape <c>%</c>, <c>_</c> and the escape character in a <c>LIKE</c>.
    /// </summary>
    public string Text { get; }
}
