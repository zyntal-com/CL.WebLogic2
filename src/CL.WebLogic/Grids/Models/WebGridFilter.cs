namespace CL.WebLogic.Grids.Models;

/// <summary>
/// One column filter a data grid asked for. It is one of <see cref="WebGridTextFilter"/>,
/// <see cref="WebGridNumberFilter"/>, <see cref="WebGridDateFilter"/> and <see cref="WebGridChoiceFilter"/>;
/// which one is decided by the server's <see cref="WebGridRules"/>, never by the request.
/// </summary>
public abstract record WebGridFilter
{
    private protected WebGridFilter(string column) => Column = column;

    /// <summary>A column name from the server's own list, spelled as the list spells it.</summary>
    public string Column { get; }
}
