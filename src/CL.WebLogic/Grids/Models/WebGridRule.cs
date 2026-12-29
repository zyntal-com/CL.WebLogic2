namespace CL.WebLogic.Grids.Models;

internal enum WebGridRuleKind
{
    Text,
    Number,
    Date,
    Choices
}

internal sealed record WebGridRule(string Column, WebGridRuleKind Kind, string[] Values);
