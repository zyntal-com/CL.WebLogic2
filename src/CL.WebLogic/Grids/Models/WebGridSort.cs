namespace CL.WebLogic.Grids.Models;

/// <summary>One level of sorting of a data grid.</summary>
/// <param name="Column">A column name from the server's own list, spelled as the list spells it.</param>
/// <param name="Descending">True for the largest first.</param>
public sealed record WebGridSort(string Column, bool Descending);
