using CL.WebLogic.Grids.Models;

namespace CL.WebLogic.Tests.Grids;

public sealed class WebGridRequestTests
{
    private static readonly WebGridRules Rules = new WebGridRules { DefaultPageSize = 10, MaxPageSize = 50 }
        .Sortable("id", "Customer", "city", "amount", "date")
        .Text("customer")
        .Number("amount")
        .Date("date")
        .Choices("status", "open", "Paid", "late");

    private static WebGridRequest Parse(string query) => WebGridRequest.Parse(query, Rules);

    private static T Only<T>(string query) where T : WebGridFilter => Assert.IsType<T>(Assert.Single(Parse(query).Filters));

    [Fact]
    public void AnEmptyQuery_IsTheFirstPageWithTheDefaultSize()
    {
        var ask = Parse("");

        Assert.Equal((1, 10, ""), (ask.Page, ask.Size, ask.Search));
        Assert.Empty(ask.Sort);
        Assert.Empty(ask.Filters);
    }

    [Theory]
    [InlineData("?size=25", 25)]
    [InlineData("?size=1000000", 50)]
    [InlineData("?size=0", 10)]
    [InlineData("?size=-5", 10)]
    [InlineData("?size=1e3", 10)]
    [InlineData("?size=99999999999999", 10)]
    public void Size_IsKeptInsideTheLimits(string query, int size) => Assert.Equal(size, Parse(query).Size);

    [Fact]
    public void Paginate_BringsAPagePastTheEndBack_AndKeepsTheCap()
    {
        var page = Parse("?page=9999&size=500").Paginate(120);

        Assert.Equal((3, 50, 100L), (page.Page, page.PageSize, page.Skip));
    }

    [Fact]
    public void Sort_KeepsOnlyListedNames_SpelledAsListed_Once_UpToFour()
    {
        var ask = Parse("?sort=-CUSTOMER,password,customer,,amount,-date,id,city");

        Assert.Equal(
            [new WebGridSort("Customer", true), new("amount", false), new("date", true), new("id", false)],
            ask.Sort);
    }

    [Fact]
    public void Search_IsTrimmedCleanedAndCut_NeverThroughACharacter()
    {
        Assert.Equal("a b", Parse("?q=%20a%00b%0A").Search);
        Assert.Equal(new string('x', 100), Parse("?q=" + new string('x', 300)).Search);
        Assert.Equal(new string('x', 99), Parse("?q=" + new string('x', 99) + "%F0%9F%98%80").Search);
    }

    [Fact]
    public void TextFilter_IsTrimmedAndCut_AndAnEmptyOneIsNoFilter()
    {
        Assert.Equal("Nord & Co", Only<WebGridTextFilter>("?f.customer=%20Nord%20%26%20Co%20").Text);
        Assert.Equal(100, Only<WebGridTextFilter>("?f.customer=" + new string('x', 500)).Text.Length);
        Assert.Empty(Parse("?f.customer=%20%00").Filters);
    }

    [Theory]
    [InlineData("100..500", "100", "500")]
    [InlineData("-2.5..", "-2.5", null)]
    [InlineData("..0.75", null, "0.75")]
    public void NumberRange_HasOneOrTwoEnds(string value, string? min, string? max)
    {
        var filter = Only<WebGridNumberFilter>("?f.amount=" + value);

        Assert.Equal(min, filter.Min?.ToString(System.Globalization.CultureInfo.InvariantCulture));
        Assert.Equal(max, filter.Max?.ToString(System.Globalization.CultureInfo.InvariantCulture));
    }

    [Theory]
    [InlineData("100")]
    [InlineData("..")]
    [InlineData("1,5..")]
    [InlineData("1e3..")]
    [InlineData("1...5")]
    [InlineData(".5..")]
    [InlineData("10..abc")]
    [InlineData("999999999999999999999999999999999..")]
    [InlineData("1;DROP TABLE x..")]
    public void NumberRange_ThatCannotBeRead_IsLeftOut(string value) =>
        Assert.Empty(Parse("?f.amount=" + Uri.EscapeDataString(value)).Filters);

    [Fact]
    public void DateRange_TakesIsoDaysOnly()
    {
        var filter = Only<WebGridDateFilter>("?f.date=2026-01-01..2026-12-31");
        Assert.Equal((new DateOnly(2026, 1, 1), new DateOnly(2026, 12, 31)), (filter.From, filter.To));
        Assert.Null(Only<WebGridDateFilter>("?f.date=..2026-12-31").From);
        Assert.Null(Only<WebGridDateFilter>("?f.date=2026-01-01..").To);

        foreach (var bad in new[] { "2026-01-01", "01-02-2026..", "2026-02-30..", "2026-01-01T10:00.." })
            Assert.Empty(Parse("?f.date=" + bad).Filters);
    }

    [Fact]
    public void Choices_KeepOnlyListedValues_SpelledAsListed()
    {
        Assert.Equal(["open", "Paid"], Only<WebGridChoiceFilter>("?f.status=PAID,bogus,open,paid").Values);
        Assert.Empty(Parse("?f.status=bogus").Filters);
        Assert.Empty(Parse("?f.status=").Filters);
    }

    [Fact]
    public void AColumnWithoutAFilter_AndAnUnknownOne_AreLeftOut()
    {
        Assert.Empty(Parse("?f.city=Odense&f.password=x&customer=y").Filters);
    }

    [Fact]
    public void Filters_ComeWithTheirColumnAsListed()
    {
        var ask = Parse("?F.STATUS=open&f.Customer=a");

        Assert.Equal(["customer", "status"], ask.Filters.Select(f => f.Column));
    }

    [Theory]
    [InlineData("")]
    [InlineData("-a")]
    [InlineData("a,b")]
    [InlineData(" a")]
    public void AColumnName_ThatWouldBreakTheFormat_IsRefused(string name) =>
        Assert.Throws<ArgumentException>(() => new WebGridRules().Sortable(name));

    [Fact]
    public void DeclarationMistakes_AreRefused()
    {
        Assert.Throws<ArgumentException>(() => new WebGridRules().Text("a").Number("A"));
        Assert.Throws<ArgumentException>(() => new WebGridRules().Choices("a", "x,y"));
        Assert.Throws<ArgumentException>(() => new WebGridRules().Choices("a", "x", "X"));
        Assert.Throws<ArgumentException>(() => new WebGridRules().Choices("a", ""));
    }
}
