namespace Showcase.Layouts;

/// <summary>How somebody arranged a page: the groups in order, and what is in them. The shape WebLogic.UIKit sends and reads.</summary>
/// <param name="Name">The page.</param>
/// <param name="Groups">The groups in order.</param>
public sealed record PageLayout(string? Name, List<LayoutGroup>? Groups);

/// <summary>A group of the page.</summary>
/// <param name="Id">Its id; groups that visitors make get one of their own.</param>
/// <param name="Title">The name people gave it.</param>
/// <param name="Items">What is in it, in order.</param>
public sealed record LayoutGroup(string? Id, string? Title, List<LayoutItem>? Items);

/// <summary>A widget or an entry of a list.</summary>
/// <param name="Id">Which one.</param>
/// <param name="Collapsed">Only the head shows.</param>
/// <param name="Wide">Two columns.</param>
/// <param name="Closed">Taken off the page.</param>
public sealed record LayoutItem(string? Id, bool Collapsed = false, bool Wide = false, bool Closed = false);
