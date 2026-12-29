using System.Linq.Expressions;
using CL.WebLogic.Grids.Models;

namespace CL.WebLogic.Grids.Services;

public sealed partial class WebGridColumns<T>
{
    /// <summary>A text column with a "contains" filter that ignores the case of letters.</summary>
    public WebGridColumns<T> Text(string column, Expression<Func<T, string?>> selector, bool sortable = true)
    {
        ArgumentNullException.ThrowIfNull(selector);
        Rules.Text(column);
        _filters[column] = filter => Contains(selector, ((WebGridTextFilter)filter).Text);
        return sortable ? Sortable(column, selector) : this;
    }

    /// <summary>A number column with a range filter. A smaller number type converts by itself: <c>o =&gt; o.Stock</c>.</summary>
    public WebGridColumns<T> Number(string column, Expression<Func<T, decimal?>> selector, bool sortable = true)
    {
        ArgumentNullException.ThrowIfNull(selector);
        Rules.Number(column);
        _filters[column] = filter =>
        {
            var range = (WebGridNumberFilter)filter;
            var (min, max) = (range.Min, range.Max);
            return Between(selector, min is null ? null : () => min, max is null ? null : () => max, upperIncluded: true);
        };
        return sortable ? Sortable(column, selector) : this;
    }

    /// <summary>A date column with a range of days.</summary>
    public WebGridColumns<T> Date(string column, Expression<Func<T, DateOnly?>> selector, bool sortable = true)
    {
        ArgumentNullException.ThrowIfNull(selector);
        Rules.Date(column);
        _filters[column] = filter =>
        {
            var range = (WebGridDateFilter)filter;
            var (from, to) = (range.From, range.To);
            return Between(selector, from is null ? null : () => from, to is null ? null : () => to, upperIncluded: true);
        };
        return sortable ? Sortable(column, selector) : this;
    }

    /// <summary>
    /// A point-in-time column with a range of days: from midnight of the first up to, not including, midnight after the
    /// last. The days are those of the stored value (UTC days for stored UTC times).
    /// </summary>
    public WebGridColumns<T> Date(string column, Expression<Func<T, DateTime?>> selector, bool sortable = true)
    {
        ArgumentNullException.ThrowIfNull(selector);
        Rules.Date(column);
        _filters[column] = filter =>
        {
            var range = (WebGridDateFilter)filter;
            DateTime? from = range.From?.ToDateTime(TimeOnly.MinValue);
            // The day after the last day of the calendar does not exist; there is nothing after it to leave out.
            DateTime? end = range.To is { } to && to < DateOnly.MaxValue ? to.AddDays(1).ToDateTime(TimeOnly.MinValue) : null;
            if (from is null && end is null) from = DateTime.MinValue;
            return Between(selector, from is null ? null : () => from, end is null ? null : () => end, upperIncluded: false);
        };
        return sortable ? Sortable(column, selector) : this;
    }

    /// <summary>A text column with a filter that picks among <paramref name="values"/>.</summary>
    public WebGridColumns<T> Choices(string column, Expression<Func<T, string?>> selector, params string[] values)
    {
        ArgumentNullException.ThrowIfNull(values);
        return Choices(column, selector, values.ToDictionary(v => v, v => (string?)v, StringComparer.Ordinal));
    }

    /// <summary>
    /// Like <see cref="Choices(string, Expression{Func{T, string}}, string[])"/>, saying whether the column can also be
    /// sorted by.
    /// </summary>
    public WebGridColumns<T> Choices(string column, Expression<Func<T, string?>> selector, bool sortable, params string[] values)
    {
        ArgumentNullException.ThrowIfNull(values);
        return Choices(column, selector, values.ToDictionary(v => v, v => (string?)v, StringComparer.Ordinal), sortable);
    }

    /// <summary>
    /// A column of any type (an enum, a number) with a filter that picks among <paramref name="values"/>: the key is the
    /// word the browser sends, the value what the column holds then.
    /// </summary>
    public WebGridColumns<T> Choices<TValue>(string column, Expression<Func<T, TValue>> selector, IReadOnlyDictionary<string, TValue> values, bool sortable = true)
    {
        ArgumentNullException.ThrowIfNull(selector);
        ArgumentNullException.ThrowIfNull(values);
        var map = new Dictionary<string, TValue>(values, StringComparer.Ordinal);
        Rules.Choices(column, [.. map.Keys]);
        _filters[column] = filter =>
        {
            List<TValue> picked = [.. ((WebGridChoiceFilter)filter).Values.Select(word => map[word])];
            Expression<Func<List<TValue>>> list = () => picked;
            var contains = Expression.Call(list.Body, typeof(List<TValue>).GetMethod(nameof(List<TValue>.Contains), [typeof(TValue)])!, selector.Body);
            return Expression.Lambda<Func<T, bool>>(contains, selector.Parameters);
        };
        return sortable ? Sortable(column, selector) : this;
    }

    // selector != null && selector.ToLowerInvariant().Contains(wanted): translated to an escaped, parameterized LIKE.
    // Invariant on both sides: the request's culture is the current one here, and Turkish lowers "I" to a dotless "i".
    private static Expression<Func<T, bool>> Contains(Expression<Func<T, string?>> selector, string text)
    {
        var lowered = text.ToLowerInvariant();
        Expression<Func<string>> wanted = () => lowered;
        var lower = Expression.Call(selector.Body, typeof(string).GetMethod(nameof(string.ToLowerInvariant), Type.EmptyTypes)!);
        var contains = Expression.Call(lower, typeof(string).GetMethod(nameof(string.Contains), [typeof(string)])!, wanted.Body);
        var present = Expression.NotEqual(selector.Body, Expression.Constant(null, typeof(string)));
        return Expression.Lambda<Func<T, bool>>(Expression.AndAlso(present, contains), selector.Parameters);
    }

    // The bounds are captured variables, not constants, so a provider sends them as parameters.
    private static Expression<Func<T, bool>> Between<TValue>(Expression<Func<T, TValue>> selector, Expression<Func<TValue>>? from, Expression<Func<TValue>>? to, bool upperIncluded)
    {
        Expression? all = from is null ? null : Expression.GreaterThanOrEqual(selector.Body, from.Body);
        if (to is not null)
        {
            var upper = upperIncluded ? Expression.LessThanOrEqual(selector.Body, to.Body) : Expression.LessThan(selector.Body, to.Body);
            all = all is null ? upper : Expression.AndAlso(all, upper);
        }

        return Expression.Lambda<Func<T, bool>>(all!, selector.Parameters);
    }
}
