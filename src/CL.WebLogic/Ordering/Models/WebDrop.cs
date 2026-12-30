using System.ComponentModel.DataAnnotations;

namespace CL.WebLogic.Ordering.Models;

/// <summary>
/// What the UI kit's drag lists post to <c>data-save</c> when an item is let go; read it with
/// <c>request.BindJsonAsync&lt;WebDrop&gt;</c>. Everything in it comes from the browser: it says what somebody asks for,
/// not what they may do. The item's own <c>data</c> is left out on purpose; look it up by <see cref="Id"/>.
/// </summary>
public sealed record WebDrop : IValidatableObject
{
    /// <summary>Longest id, kind or list name.</summary>
    public const int MaxNameLength = 200;

    /// <summary>Most items in the list an item was dropped in.</summary>
    public const int MaxItems = 1000;

    /// <summary>The item that was moved (<c>data-id</c>).</summary>
    [Required, StringLength(MaxNameLength)]
    public string? Id { get; init; }

    /// <summary>Its <c>data-kind</c>, or null.</summary>
    [StringLength(MaxNameLength)]
    public string? Kind { get; init; }

    /// <summary>The list it came from (<c>data-list</c>, else the element's id).</summary>
    [StringLength(MaxNameLength)]
    public string? From { get; init; }

    /// <summary>The list it was dropped in. Compare it with the lists you know.</summary>
    [StringLength(MaxNameLength)]
    public string? To { get; init; }

    /// <summary>Its place in that list, or -1 for a zone.</summary>
    public int Index { get; init; }

    /// <summary>The item now after it, or null.</summary>
    [StringLength(MaxNameLength)]
    public string? Before { get; init; }

    /// <summary>The ids shown in that list, in their new order; empty for a zone.</summary>
    public IReadOnlyList<string>? Order { get; init; }

    /// <summary>The list it came from keeps its item (<c>data-copy</c>).</summary>
    public bool Copy { get; init; }

    /// <summary>Dropped on a zone (<c>data-zone</c>, such as a bin), which takes the item without keeping it.</summary>
    public bool IsZone => Index == -1 && Order is { Count: 0 };

    /// <inheritdoc/>
    public IEnumerable<ValidationResult> Validate(ValidationContext validationContext)
    {
        if (!IsConsistent())
            yield return new ValidationResult("That is not a move in a list.", [nameof(Order)]);
    }

    private bool IsConsistent()
    {
        if (Order is null || Order.Count > MaxItems)
            return false;
        if (IsZone)
            return true;
        if (Index < 0 || Index >= Order.Count || !string.Equals(Order[Index], Id, StringComparison.Ordinal))
            return false;
        var next = Index + 1 < Order.Count ? Order[Index + 1] : null;
        var seen = new HashSet<string>(StringComparer.Ordinal);
        return string.Equals(Before, next, StringComparison.Ordinal)
            && Order.All(id => id is { Length: > 0 and <= MaxNameLength } && seen.Add(id));
    }
}
