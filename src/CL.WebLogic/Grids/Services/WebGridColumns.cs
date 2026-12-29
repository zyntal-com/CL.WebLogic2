using System.Linq.Expressions;
using CL.WebLogic.Grids.Models;
using CL.WebLogic.Runtime.Models;

namespace CL.WebLogic.Grids.Services;

/// <summary>
/// The columns of a data grid over <typeparamref name="T"/>: the server's list of what may be sorted and filtered
/// (<see cref="Rules"/>) together with the property behind each name, so a request can be applied to a LINQ query or
/// a list without any query text. Values reach the query as captured variables, which providers send as
/// parameters. Declare it once and share it; adding columns while requests are read is not safe.
/// </summary>
/// <typeparam name="T">The row type.</typeparam>
public sealed partial class WebGridColumns<T>
{
    private readonly Dictionary<string, Order> _orders = new(StringComparer.Ordinal);
    private readonly Dictionary<string, Func<WebGridFilter, Expression<Func<T, bool>>>> _filters = new(StringComparer.Ordinal);
    private readonly List<Expression<Func<T, string?>>> _search = [];
    private Order? _key;

    /// <summary>Columns with the usual page sizes.</summary>
    public WebGridColumns() : this(25) { }

    /// <summary>Columns with their own page sizes.</summary>
    public WebGridColumns(int defaultPageSize, int maxPageSize = WebPagination.DefaultMaxPageSize) =>
        Rules = new WebGridRules { DefaultPageSize = defaultPageSize, MaxPageSize = maxPageSize };

    /// <summary>The allow-list built from the declarations.</summary>
    public WebGridRules Rules { get; }

    private delegate IOrderedQueryable<T> Order(IQueryable<T> query, bool descending, bool first);

    /// <summary>
    /// The value no two rows share (the id). Always the last level of sorting, so a row cannot show on two pages.
    /// Required before rows can be sorted.
    /// </summary>
    public WebGridColumns<T> Key<TKey>(Expression<Func<T, TKey>> key, bool descending = false)
    {
        var order = OrderOf(key);
        _key = (query, _, first) => order(query, descending, first);
        return this;
    }

    /// <summary>A column that can be sorted by.</summary>
    public WebGridColumns<T> Sortable<TKey>(string column, Expression<Func<T, TKey>> selector)
    {
        ArgumentNullException.ThrowIfNull(selector);
        Rules.Sortable(column);
        _orders[column] = OrderOf(selector);
        return this;
    }

    /// <summary>
    /// Columns that rows can be grouped by (<c>group=</c>). Each must already be sortable, since
    /// <see cref="OrderBy"/> puts the rows of a group together by sorting on it first.
    /// </summary>
    /// <exception cref="ArgumentException">A column is not sortable here.</exception>
    public WebGridColumns<T> Groupable(params string[] columns)
    {
        ArgumentNullException.ThrowIfNull(columns);
        foreach (var column in columns)
        {
            if (column is null || !_orders.ContainsKey(column))
                throw new ArgumentException($"Declare '{column}' as a sortable column before grouping by it.", nameof(columns));
            Rules.Groupable(column);
        }

        return this;
    }

    /// <summary>The texts the search box looks in. Every word must be in at least one of them, in any case of letters.</summary>
    public WebGridColumns<T> Searchable(params Expression<Func<T, string?>>[] selectors)
    {
        ArgumentNullException.ThrowIfNull(selectors);
        _search.AddRange(selectors);
        return this;
    }

    /// <summary>Reads the request against <see cref="Rules"/>.</summary>
    public WebGridRequest Read(WebRequestContext request) => WebGridRequest.Read(request, Rules);

    private static Order OrderOf<TKey>(Expression<Func<T, TKey>> key)
    {
        ArgumentNullException.ThrowIfNull(key);
        return (query, descending, first) => (first, descending) switch
        {
            (true, false) => query.OrderBy(key),
            (true, true) => query.OrderByDescending(key),
            (false, false) => ((IOrderedQueryable<T>)query).ThenBy(key),
            (false, true) => ((IOrderedQueryable<T>)query).ThenByDescending(key)
        };
    }
}
