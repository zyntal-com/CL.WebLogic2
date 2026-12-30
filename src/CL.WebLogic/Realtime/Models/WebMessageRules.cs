namespace CL.WebLogic.Realtime.Models;

/// <summary>Limits of a written message.</summary>
public sealed record WebMessageRules
{
    /// <summary>Longest text.</summary>
    public int MaxTextLength { get; init; } = 2000;

    /// <summary>Longest subject.</summary>
    public int MaxSubjectLength { get; init; } = 120;
}
