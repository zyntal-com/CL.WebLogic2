namespace Showcase.House;

/// <summary>A widget on the board: where it is in the list, and its state.</summary>
/// <param name="Id">The widget.</param>
/// <param name="Collapsed">Only the head shows.</param>
/// <param name="Wide">Two columns.</param>
/// <param name="Closed">On the shelf.</param>
public sealed record WidgetPlace(string Id, bool Collapsed = false, bool Wide = false, bool Closed = false);
