using CL.WebLogic.Ordering.Models;
using CodeLogic.Core.Results;

namespace CL.WebLogic.Ordering.Services;

/// <summary>Works out the new order of a list after a drop. Saving it is the app's job.</summary>
public static class WebDragOrder
{
    /// <summary>
    /// The list <paramref name="drop"/> landed in, with the item at its new place. The move is applied to what is stored
    /// now, not replaced by what the browser shows: items the page did not show (filtered, paged, added meanwhile)
    /// stay where they are.
    /// </summary>
    /// <param name="drop">The validated drop.</param>
    /// <param name="list">The ids now in the target list, in their stored order. Only pass a list the user may arrange.</param>
    /// <param name="movable">
    /// The ids the user may move, from whatever list they come (this is the authorization check). Ids are compared
    /// character for character (ordinal), here and in <paramref name="list"/>, whatever comparer a set was made with.
    /// </param>
    /// <returns>The new order, to save as a whole; or <see cref="WebDragErrorCodes"/>.</returns>
    public static Result<IReadOnlyList<string>> Place(WebDrop drop, IReadOnlyList<string> list, IReadOnlyCollection<string> movable)
    {
        ArgumentNullException.ThrowIfNull(drop);
        ArgumentNullException.ThrowIfNull(list);
        ArgumentNullException.ThrowIfNull(movable);
        if (drop.IsZone)
            return Result<IReadOnlyList<string>>.Failure(Error.Validation(WebDragErrorCodes.Zone, "That place keeps no order."));
        if (drop.Id is not { Length: > 0 } id || drop.Order is not { } shown || !movable.Contains(id, StringComparer.Ordinal))
            return Changed();

        var known = list.ToHashSet(StringComparer.Ordinal);
        if (shown.Any(other => other != id && !known.Contains(other)))
            return Changed();

        var result = list.Where(other => !string.Equals(other, id, StringComparison.Ordinal)).ToList();
        var at = result.Count;
        if (drop.Before is { } before)
        {
            at = result.IndexOf(before);
            if (at < 0)
                return Changed();
        }
        else if (shown.Count > 1)
        {
            // Last of what was shown: right after the one above it, ahead of anything the page did not show.
            var above = result.IndexOf(shown[^2]);
            if (above < 0)
                return Changed();
            at = above + 1;
        }
        result.Insert(at, id);
        return Result<IReadOnlyList<string>>.Success(result);

        static Result<IReadOnlyList<string>> Changed() =>
            Result<IReadOnlyList<string>>.Failure(Error.Conflict(WebDragErrorCodes.Changed, "The list has changed. Load the page again."));
    }
}
