namespace Showcase.Pages;

/// <summary>What the desk page keeps: the jobs in their order, and the latest notes.</summary>
public sealed class DeskState
{
    /// <summary>The jobs, first one first.</summary>
    public List<DeskJob> Jobs { get; set; } =
    [
        new("1", "Call the ferry about Friday"), new("2", "Order more oak"), new("3", "Wrap the school's lamps"),
        new("4", "Water the plants")
    ];

    /// <summary>The latest notes, oldest first.</summary>
    public List<DeskNote> Notes { get; set; } = [];
}

/// <summary>A job on the list.</summary>
public sealed record DeskJob(string Id, string Text);

/// <summary>A note somebody left.</summary>
public sealed record DeskNote(string Text, DateTimeOffset At);
