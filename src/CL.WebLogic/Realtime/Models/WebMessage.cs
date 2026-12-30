namespace CL.WebLogic.Realtime.Models;

/// <summary>A message or reply somebody wrote, read by <c>request.ReadMessageAsync</c>. Show it as text only.</summary>
/// <param name="Text">What was written: trimmed, with <c>\n</c> line ends.</param>
/// <param name="Thread">The conversation it answers, or null. The browser chose it: check that the sender takes part.</param>
/// <param name="To">Who a new message is for, or null. The browser chose it: check that the sender may write there.</param>
/// <param name="Subject">The subject of a new message, or null.</param>
public sealed record WebMessage(string Text, string? Thread, string? To, string? Subject);
