using System.Globalization;
using CL.WebLogic.Grids.Models;
using CL.WebLogic.Grids.Services;

namespace CL.WebLogic.Tests.Grids;

public sealed class WebGridColumnsTests
{
    private enum State { Open, Paid }

    private sealed record Order(int Id, string? Customer, string City, State State, int Lines, decimal Amount, DateOnly Date, DateTime Sent);

    private static readonly Order[] Orders =
    [
        new(1, "Café Nord", "Odense", State.Open, 1, 100m, new(2026, 1, 1), new(2026, 1, 1, 0, 0, 0)),
        new(2, "Lund Møbler", "Aarhus", State.Paid, 5, 250.50m, new(2026, 1, 2), new(2026, 1, 2, 23, 59, 59)),
        new(3, null, "Vejle", State.Paid, 9, 900m, new(2026, 1, 3), new(2026, 1, 3, 0, 0, 0)),
        new(4, "100% Nord", "Odense", State.Open, 5, 100m, new(2026, 2, 1), new(2026, 2, 1, 12, 0, 0))
    ];

    private static readonly WebGridColumns<Order> Columns = new WebGridColumns<Order>(defaultPageSize: 10, maxPageSize: 3)
        .Key(o => o.Id)
        .Sortable("id", o => o.Id)
        .Text("customer", o => o.Customer)
        .Choices("city", o => o.City, "Odense", "Aarhus")
        .Choices("state", o => o.State, new Dictionary<string, State> { ["open"] = State.Open, ["paid"] = State.Paid })
        .Number("lines", o => o.Lines)
        .Number("amount", o => o.Amount)
        .Date("date", o => o.Date)
        .Date("sent", o => o.Sent)
        .Searchable(o => o.Customer, o => o.City);

    private static int[] Ids(string query) =>
        [.. Columns.Page(Orders, WebGridRequest.Parse(query, Columns.Rules)).Items.Select(o => o.Id)];

    private static int[] All(string query)
    {
        var ask = WebGridRequest.Parse(query, Columns.Rules);
        return [.. Columns.Where(Orders.AsQueryable(), ask).Select(o => o.Id)];
    }

    [Theory]
    [InlineData("?f.customer=NORD", new[] { 1, 4 })]
    [InlineData("?f.customer=%25", new[] { 4 })]
    [InlineData("?f.city=odense,aarhus", new[] { 1, 2, 4 })]
    [InlineData("?f.state=paid", new[] { 2, 3 })]
    [InlineData("?f.lines=2..5", new[] { 2, 4 })]
    [InlineData("?f.lines=4.5..5.5", new[] { 2, 4 })]
    [InlineData("?f.amount=100..100", new[] { 1, 4 })]
    [InlineData("?f.amount=..99.99", new int[0])]
    [InlineData("?f.date=2026-01-02..2026-01-03", new[] { 2, 3 })]
    [InlineData("?f.sent=2026-01-01..2026-01-02", new[] { 1, 2 })]
    [InlineData("?f.sent=..9999-12-31", new[] { 1, 2, 3, 4 })]
    [InlineData("?f.sent=2026-01-03..", new[] { 3, 4 })]
    [InlineData("?q=nord%20odense", new[] { 1, 4 })]
    [InlineData("?q=vejle", new[] { 3 })]
    [InlineData("?f.state=open&f.lines=2..&q=nord", new[] { 4 })]
    public void SearchAndFilters_KeepTheRightRows(string query, int[] ids) => Assert.Equal(ids, All(query));

    [Fact]
    public void Sort_UsesEveryLevel_ThenTheKey()
    {
        Assert.Equal([1, 4, 2], Ids("?sort=amount"));
        Assert.Equal([3, 2, 1], Ids("?sort=-amount"));
        Assert.Equal([4, 1, 2], Ids("?sort=amount,-lines"));
        Assert.Equal([1, 2, 3], Ids(""));
    }

    [Fact]
    public void Page_CountsAfterFiltering_AndTakesThePage()
    {
        var result = Columns.Page(Orders, WebGridRequest.Parse("?size=100&page=2", Columns.Rules));

        Assert.Equal((2, 3, 4L, 2), (result.Pagination.Page, result.Pagination.PageSize, result.Pagination.TotalItems, result.Pagination.TotalPages));
        Assert.Equal([4], result.Items.Select(o => o.Id));
        Assert.Equal(2, Columns.Page(Orders, WebGridRequest.Parse("?f.state=paid&page=9", Columns.Rules)).Pagination.TotalItems);
    }

    [Theory]
    [InlineData("?f.customer=INFO")]
    [InlineData("?f.customer=info")]
    [InlineData("?q=INFO")]
    public void Matching_IgnoresTheRequestCulture(string query)
    {
        Order[] rows = [Orders[0] with { Id = 1, Customer = "INFO desk" }, Orders[0] with { Id = 2, Customer = "info [x]" }];
        var before = CultureInfo.CurrentCulture;
        CultureInfo.CurrentCulture = CultureInfo.GetCultureInfo("tr-TR");
        try
        {
            Assert.Equal("\u0131", "I".ToLower(CultureInfo.CurrentCulture)); // the culture that shows the difference
            Assert.Equal([1, 2], Columns.Page(rows, WebGridRequest.Parse(query, Columns.Rules)).Items.Select(o => o.Id));
        }
        finally
        {
            CultureInfo.CurrentCulture = before;
        }
    }

    [Theory]
    [InlineData("?q=nord%E3%80%80odense")]
    [InlineData("?q=nord%C2%A0odense")]
    public void Search_SplitsWordsAtAnyWhiteSpace(string query) => Assert.Equal([1, 4], All(query));

    [Fact]
    public void Group_IsSortedFirst_InTheDirectionSortGivesIt()
    {
        var columns = new WebGridColumns<Order>()
            .Key(o => o.Id)
            .Sortable("state", o => o.State)
            .Sortable("lines", o => o.Lines)
            .Sortable("amount", o => o.Amount)
            .Groupable("state");
        WebGridRequest Ask(string query) => WebGridRequest.Parse(query, columns.Rules);
        int[] Sorted(string query) => [.. columns.Page(Orders, Ask(query)).Items.Select(o => o.Id)];

        Assert.Equal("state", Ask("?group=STATE").Group);
        Assert.Null(Ask("?group=amount").Group);
        Assert.Null(Ask("?group=").Group);
        Assert.Equal([1, 4, 2, 3], Sorted("?group=state"));
        Assert.Equal([4, 1, 3, 2], Sorted("?group=state&sort=-lines"));
        Assert.Equal([2, 3, 1, 4], Sorted("?group=state&sort=amount,-state"));
    }

    [Fact]
    public void Groupable_NeedsASortableColumn_AndARequestReadWithOtherRulesIsRefused()
    {
        Assert.Throws<ArgumentException>(() => new WebGridColumns<Order>().Groupable("city"));

        var other = new WebGridRules().Groupable("secret");

        Assert.Throws<InvalidOperationException>(() => { Columns.OrderBy(Orders.AsQueryable(), WebGridRequest.Parse("?group=secret", other)); });
    }

    [Fact]
    public void Choices_OfStrings_CanBeLeftUnsortable()
    {
        var columns = new WebGridColumns<Order>().Key(o => o.Id).Choices("city", o => o.City, false, "Odense", "Aarhus");
        var ask = WebGridRequest.Parse("?sort=-city&f.city=aarhus", columns.Rules);

        Assert.Empty(ask.Sort);
        Assert.Equal([2], columns.Page(Orders, ask).Items.Select(o => o.Id));
    }

    [Fact]
    public void Search_LooksForNoMoreThanEightWords()
    {
        var ask = WebGridRequest.Parse("?q=a+b+c+d+e+f+g+h+i+j", Columns.Rules);

        Assert.Equal(WebGridColumns<Order>.MaxSearchWords, Columns.Conditions(ask).Count);
    }

    [Fact]
    public void Values_ReachTheQueryAsCapturedVariables_NotAsConstants()
    {
        var ask = WebGridRequest.Parse("?f.customer=zz&f.city=Odense&f.lines=7..8&f.date=2026-03-04..&q=qq", Columns.Rules);

        var text = string.Join(" ", Columns.Conditions(ask).Select(c => c.ToString()));

        Assert.DoesNotContain("\"zz\"", text);
        Assert.DoesNotContain("\"qq\"", text);
        Assert.DoesNotContain("Odense", text);
        Assert.DoesNotContain("2026", text);
    }

    [Fact]
    public void ARequestReadWithOtherRules_IsRefused_NotQuietlyWidened()
    {
        var other = new WebGridRules().Sortable("secret").Text("secret");

        Assert.Throws<InvalidOperationException>(() => Columns.Conditions(WebGridRequest.Parse("?f.secret=x", other)));
        Assert.Throws<InvalidOperationException>(() => Columns.OrderBy(Orders.AsQueryable(), WebGridRequest.Parse("?sort=secret", other)));
    }

    [Fact]
    public void Sorting_WithoutAKey_IsAMistake()
    {
        var columns = new WebGridColumns<Order>().Sortable("id", o => o.Id);

        Assert.Throws<InvalidOperationException>(() => columns.Page(Orders, WebGridRequest.Parse("", columns.Rules)));
    }
}
