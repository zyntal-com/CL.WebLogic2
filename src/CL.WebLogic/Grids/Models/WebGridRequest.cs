using System.Globalization;
using CL.WebLogic.Runtime.Models;
using Microsoft.AspNetCore.WebUtilities;

namespace CL.WebLogic.Grids.Models;

/// <summary>
/// What a server-side data grid asks for:
/// <c>?page=2&amp;size=25&amp;sort=amount,-date&amp;group=city&amp;q=lund&amp;f.customer=nord&amp;f.amount=100..500&amp;f.date=2026-01-01..&amp;f.status=open,paid</c>.
/// Everything in it comes from the browser, so it is read against the server's <see cref="WebGridRules"/>: unknown
/// columns and values that cannot be read are left out, and numbers are kept inside their limits. It never fails.
/// Which rows the visitor may see is not part of it: filter for that yourself, before counting.
/// </summary>
public sealed class WebGridRequest
{
    /// <summary>A column filter is the query parameter with this before the column name.</summary>
    public const string FilterPrefix = "f.";

    private readonly int _maxSize;

    private WebGridRequest(int page, int size, int maxSize, IReadOnlyList<WebGridSort> sort, string? group, string search, IReadOnlyList<WebGridFilter> filters) =>
        (Page, Size, _maxSize, Sort, Group, Search, Filters) = (page, size, maxSize, sort, group, search, filters);

    /// <summary>The page asked for, 1 or more. It may be past the end: <see cref="Paginate"/> brings it back.</summary>
    public int Page { get; }

    /// <summary>Rows per page, between 1 and <see cref="WebGridRules.MaxPageSize"/>.</summary>
    public int Size { get; }

    /// <summary>The sorting asked for, first level first, at most <see cref="WebGridRules.MaxSortLevels"/>.</summary>
    public IReadOnlyList<WebGridSort> Sort { get; }

    /// <summary>
    /// The column the rows are grouped by (<c>group=</c>), or null. Sort by it before <see cref="Sort"/>, in the
    /// direction <see cref="Sort"/> gives that column if it is named there, else ascending.
    /// </summary>
    public string? Group { get; }

    /// <summary>The search text, trimmed and cut; empty when there is none. Give it to a query as a parameter.</summary>
    public string Search { get; }

    /// <summary>The column filters asked for, at most one for a column, in the order the rules list them.</summary>
    public IReadOnlyList<WebGridFilter> Filters { get; }

    /// <summary>Reads the request's query string.</summary>
    public static WebGridRequest Read(WebRequestContext request, WebGridRules rules)
    {
        ArgumentNullException.ThrowIfNull(request);
        ArgumentNullException.ThrowIfNull(rules);
        return Read(request.GetQuery, rules);
    }

    /// <summary>Like <see cref="Read(WebRequestContext, WebGridRules)"/>, for a query string such as <c>?page=2</c>.</summary>
    public static WebGridRequest Parse(string? queryString, WebGridRules rules)
    {
        ArgumentNullException.ThrowIfNull(rules);
        var query = QueryHelpers.ParseQuery(queryString);
        return Read(key => query.TryGetValue(key, out var value) && value.Count > 0 ? value[0] : null, rules);
    }

    /// <summary>WebLogic's page arithmetic for a list of <paramref name="total"/> matches: count first, then take Skip and PageSize.</summary>
    public WebPagination Paginate(long total) => WebPagination.Create(Page, Size, total, _maxSize);

    private static WebGridRequest Read(Func<string, string?> query, WebGridRules rules)
    {
        var max = Math.Max(1, rules.MaxPageSize);
        var asked = int.TryParse(query("size"), NumberStyles.None, CultureInfo.InvariantCulture, out var size) && size >= 1;
        size = Math.Clamp(asked ? size : rules.DefaultPageSize, 1, max);

        var sort = new List<WebGridSort>();
        foreach (var part in (query("sort") ?? "").Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries))
        {
            var descending = part.StartsWith('-');
            var name = rules.SortName(descending ? part[1..] : part);
            if (name is null || sort.Any(one => one.Column == name)) continue;
            sort.Add(new WebGridSort(name, descending));
            if (sort.Count == WebGridRules.MaxSortLevels) break;
        }

        var filters = new List<WebGridFilter>();
        foreach (var rule in rules.Filters)
        {
            if (query(FilterPrefix + rule.Column) is { } value && WebGridValues.Filter(rule, value) is { } filter)
                filters.Add(filter);
        }

        var group = rules.GroupName((query("group") ?? "").Trim());
        return new WebGridRequest(WebPagination.ParsePage(query("page")), size, max, sort, group, WebGridValues.Text(query("q")), filters);
    }
}
