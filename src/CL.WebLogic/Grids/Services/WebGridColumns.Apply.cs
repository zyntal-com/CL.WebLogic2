using System.Linq.Expressions;
using CL.WebLogic.Grids.Models;
using CL.WebLogic.Runtime.Models;

namespace CL.WebLogic.Grids.Services;

public sealed partial class WebGridColumns<T>
{
    /// <summary>No more words of a search than this are looked for.</summary>
    public const int MaxSearchWords = 8;

    /// <summary>
    /// The conditions of the search and the filters, all of which a row must meet. For query builders that take
    /// predicates; <see cref="Where"/> applies them to a LINQ query.
    /// </summary>
    /// <exception cref="InvalidOperationException">The request filters a column that is not declared here.</exception>
    public IReadOnlyList<Expression<Func<T, bool>>> Conditions(WebGridRequest ask)
    {
        ArgumentNullException.ThrowIfNull(ask);
        var conditions = new List<Expression<Func<T, bool>>>();
        // A filter that cannot be applied must not be dropped quietly: that would show more rows than were asked for.
        foreach (var filter in ask.Filters)
            conditions.Add(_filters.TryGetValue(filter.Column, out var make) ? make(filter) : throw Undeclared(filter.Column));
        if (_search.Count == 0)
            return conditions;

        foreach (var word in ask.Search.Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries).Take(MaxSearchWords))
        {
            var row = Expression.Parameter(typeof(T), "row");
            var any = _search
                .Select(selector => Contains(selector, word))
                .Select(one => new Rebind(one.Parameters[0], row).Visit(one.Body))
                .Aggregate(Expression.OrElse);
            conditions.Add(Expression.Lambda<Func<T, bool>>(any, row));
        }

        return conditions;
    }

    /// <summary>The rows that match the search and the filters. Count these for the total.</summary>
    public IQueryable<T> Where(IQueryable<T> rows, WebGridRequest ask)
    {
        ArgumentNullException.ThrowIfNull(rows);
        return Conditions(ask).Aggregate(rows, (query, condition) => query.Where(condition));
    }

    /// <summary>Sorts by the group if the request has one, then as asked, then by <see cref="Key"/>.</summary>
    /// <exception cref="InvalidOperationException">No key is declared, or the request sorts or groups by a column not declared here.</exception>
    public IOrderedQueryable<T> OrderBy(IQueryable<T> rows, WebGridRequest ask)
    {
        ArgumentNullException.ThrowIfNull(rows);
        ArgumentNullException.ThrowIfNull(ask);
        var key = _key ?? throw new InvalidOperationException($"Declare {nameof(Key)} (the value no two rows share) before sorting a grid.");
        var query = rows;
        var first = true;
        IEnumerable<WebGridSort> levels = ask.Sort;
        if (ask.Group is { } group)
        {
            var own = ask.Sort.FirstOrDefault(one => one.Column == group);
            levels = ask.Sort.Where(one => one.Column != group).Prepend(own ?? new WebGridSort(group, false));
        }

        foreach (var (column, descending) in levels)
        {
            var order = _orders.TryGetValue(column, out var found) ? found : throw Undeclared(column);
            query = order(query, descending, first);
            first = false;
        }

        return key(query, false, first);
    }

    /// <summary>
    /// Filters, counts, sorts and takes the page, in that order. It runs the query while you wait: with a database use
    /// <see cref="Where"/>, <see cref="OrderBy"/> and the provider's asynchronous calls instead.
    /// </summary>
    public WebPagedResult<T> Page(IQueryable<T> rows, WebGridRequest ask)
    {
        var found = Where(rows, ask);
        var pagination = ask.Paginate(found.LongCount());
        var skip = (int)Math.Min(pagination.Skip, int.MaxValue);
        return new WebPagedResult<T>([.. OrderBy(found, ask).Skip(skip).Take(pagination.PageSize)], pagination);
    }

    /// <summary><see cref="Page(IQueryable{T}, WebGridRequest)"/> for a list that is in memory.</summary>
    public WebPagedResult<T> Page(IEnumerable<T> rows, WebGridRequest ask)
    {
        ArgumentNullException.ThrowIfNull(rows);
        return Page(rows.AsQueryable(), ask);
    }

    private static InvalidOperationException Undeclared(string column) =>
        new($"The column '{column}' is in the request but not declared here. Read the request with these columns.");

    private sealed class Rebind(ParameterExpression from, ParameterExpression to) : ExpressionVisitor
    {
        protected override Expression VisitParameter(ParameterExpression node) => node == from ? to : node;
    }
}
