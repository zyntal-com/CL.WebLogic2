using System.Globalization;
using CL.WebLogic.Runtime.Models;

namespace Showcase.Orders;

/// <summary>What the list shows, read from the address: it can be bookmarked, shared and used without JavaScript.</summary>
/// <param name="Status">One status, or null for all.</param>
/// <param name="Search">Words to look for.</param>
/// <param name="Sort">number, customer, deliver or total.</param>
/// <param name="Descending">Largest first.</param>
/// <param name="Page">From 1.</param>
public sealed record OrderQuery(OrderStatus? Status, string Search, string Sort, bool Descending, int Page)
{
    private static readonly string[] Sorts = ["number", "customer", "deliver", "total"];

    /// <summary>Reads the address; anything unknown becomes the standard list.</summary>
    public static OrderQuery From(WebRequestContext request)
    {
        ArgumentNullException.ThrowIfNull(request);
        var search = (request.GetQuery("q") ?? "").Trim();
        return new OrderQuery(
            Enum.TryParse<OrderStatus>(request.GetQuery("status"), ignoreCase: true, out var status) && Enum.IsDefined(status) ? status : null,
            search.Length > 60 ? search[..60] : search,
            request.GetQuery("sort") is { } sort && Sorts.Contains(sort) ? sort : "number",
            request.GetQuery("dir") != "asc",
            int.TryParse(request.GetQuery("page"), NumberStyles.None, CultureInfo.InvariantCulture, out var page) ? Math.Clamp(page, 1, 10_000) : 1);
    }

    /// <summary>The address of this list.</summary>
    public string Url
    {
        get
        {
            var parts = new List<string>();
            if (Status is { } status)
                parts.Add("status=" + status.ToString().ToLowerInvariant());
            if (Search.Length > 0)
                parts.Add("q=" + Uri.EscapeDataString(Search));
            if (Sort != "number")
                parts.Add("sort=" + Sort);
            if (!Descending)
                parts.Add("dir=asc");
            if (Page > 1)
                parts.Add("page=" + Page.ToString(CultureInfo.InvariantCulture));
            return parts.Count == 0 ? "/orders" : "/orders?" + string.Join('&', parts);
        }
    }

    /// <summary>The address behind a column's heading: the other direction when it is already sorted by it.</summary>
    public string SortUrl(string column) => (this with { Sort = column, Descending = Sort == column && !Descending, Page = 1 }).Url;

    /// <summary>The value of <c>aria-sort</c> for a column.</summary>
    public string SortState(string column) => Sort != column ? "none" : Descending ? "descending" : "ascending";
}
