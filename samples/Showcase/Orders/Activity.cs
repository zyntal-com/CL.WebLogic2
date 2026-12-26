namespace Showcase.Orders;

/// <summary>Something that happened, for the timeline.</summary>
/// <param name="At">When.</param>
/// <param name="Text">What.</param>
/// <param name="Tone">The kit's colour word: success, info, danger, neutral.</param>
/// <param name="Order">The order's number, or null.</param>
public sealed record Activity(DateTimeOffset At, string Text, string Tone, int? Order);
