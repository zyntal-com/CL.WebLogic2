using CL.WebLogic.Runtime.Models;

namespace CL.WebLogic.Grids.Models;

/// <summary>
/// What a data grid may ask for: the columns that can be sorted and filtered, and the page sizes. Anything not listed
/// here is left out of the <see cref="WebGridRequest"/>. Declare it once; reading it from several requests is safe
/// when nothing is added any more.
/// </summary>
public sealed class WebGridRules
{
    /// <summary>A longer search text, or filter text, is cut here.</summary>
    public const int MaxTextLength = 100;

    /// <summary>No more levels of sorting than this.</summary>
    public const int MaxSortLevels = 4;

    private readonly Dictionary<string, string> _sortable = new(StringComparer.OrdinalIgnoreCase);
    private readonly Dictionary<string, string> _groupable = new(StringComparer.OrdinalIgnoreCase);
    private readonly Dictionary<string, WebGridRule> _filters = new(StringComparer.OrdinalIgnoreCase);

    /// <summary>Rows per page when the request does not say. Default 25.</summary>
    public int DefaultPageSize { get; init; } = 25;

    /// <summary>The most rows per page a request can get. Default <see cref="WebPagination.DefaultMaxPageSize"/>.</summary>
    public int MaxPageSize { get; init; } = WebPagination.DefaultMaxPageSize;

    internal IReadOnlyCollection<WebGridRule> Filters => _filters.Values;

    internal string? SortName(string asked) => _sortable.GetValueOrDefault(asked);

    internal string? GroupName(string asked) => _groupable.GetValueOrDefault(asked);

    /// <summary>
    /// Lists columns that rows can be grouped by. A grouped query must sort by that column before anything else
    /// (<see cref="WebGridRequest.Group"/>).
    /// </summary>
    public WebGridRules Groupable(params string[] columns)
    {
        ArgumentNullException.ThrowIfNull(columns);
        foreach (var column in columns)
            _groupable[Checked(column)] = column;
        return this;
    }

    /// <summary>Lists columns that can be sorted by.</summary>
    public WebGridRules Sortable(params string[] columns)
    {
        ArgumentNullException.ThrowIfNull(columns);
        foreach (var column in columns)
            _sortable[Checked(column)] = column;
        return this;
    }

    /// <summary>Allows a "contains" filter on a column.</summary>
    public WebGridRules Text(string column) => Add(column, WebGridRuleKind.Text, []);

    /// <summary>Allows a number range on a column.</summary>
    public WebGridRules Number(string column) => Add(column, WebGridRuleKind.Number, []);

    /// <summary>Allows a range of days on a column.</summary>
    public WebGridRules Date(string column) => Add(column, WebGridRuleKind.Date, []);

    /// <summary>Allows picking among <paramref name="values"/> on a column. A value cannot be empty or hold a comma.</summary>
    public WebGridRules Choices(string column, params string[] values)
    {
        ArgumentNullException.ThrowIfNull(values);
        if (values.Any(v => string.IsNullOrWhiteSpace(v) || v.Contains(',') || v != v.Trim()))
            throw new ArgumentException("A choice cannot be empty, hold a comma or begin or end with a space.", nameof(values));
        if (values.Distinct(StringComparer.OrdinalIgnoreCase).Count() != values.Length)
            throw new ArgumentException("The choices of a column must differ in more than case.", nameof(values));
        return Add(column, WebGridRuleKind.Choices, [.. values]);
    }

    private WebGridRules Add(string column, WebGridRuleKind kind, string[] values)
    {
        if (!_filters.TryAdd(Checked(column), new WebGridRule(column, kind, values)))
            throw new ArgumentException($"The column '{column}' already has a filter.", nameof(column));
        return this;
    }

    // A comma or a leading minus would be read as part of the sort syntax.
    private static string Checked(string column)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(column);
        if (column.Contains(',') || column.StartsWith('-') || column != column.Trim())
            throw new ArgumentException($"'{column}' cannot be a column name: no comma, no leading '-', no spaces around it.", nameof(column));
        return column;
    }
}
