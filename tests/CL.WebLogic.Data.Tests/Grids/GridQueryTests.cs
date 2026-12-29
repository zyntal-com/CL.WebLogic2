using System.Globalization;
using CL.Data;
using CL.Data.Query;
using CL.Data.Schema;
using CL.WebLogic.Data.Services;
using CL.WebLogic.Grids.Models;
using CL.WebLogic.Grids.Services;

namespace CL.WebLogic.Data.Tests.Grids;

/// <summary>A table of the app's own, for the grid conditions.</summary>
[Table(Name = "wlt_grid_order")]
public sealed class GridOrderRow
{
    /// <summary>Id.</summary>
    [Column(Name = "id", DataType = DataType.Int, Primary = true, NotNull = true)]
    public int Id { get; set; }

    /// <summary>Customer.</summary>
    [Column(Name = "customer", DataType = DataType.String, Size = 100)]
    public string? Customer { get; set; }

    /// <summary>Status.</summary>
    [Column(Name = "status", DataType = DataType.String, Size = 20, NotNull = true)]
    public string Status { get; set; } = "";

    /// <summary>Lines.</summary>
    [Column(Name = "line_count", DataType = DataType.Int, NotNull = true)]
    public int Lines { get; set; }

    /// <summary>Sent.</summary>
    [Column(Name = "sent_utc", DataType = DataType.DateTime, NotNull = true)]
    public DateTime Sent { get; set; }
}

/// <summary>The grid's conditions and ordering become SQL that CL.Data can run.</summary>
[Collection(DataTestGroup.Name)]
public sealed class GridQueryTests(DataFixture fixture)
{
    private static readonly WebGridColumns<GridOrderRow> Columns = new WebGridColumns<GridOrderRow>()
        .Key(o => o.Id)
        .Text("customer", o => o.Customer)
        .Choices("status", o => o.Status, "open", "paid")
        .Number("lines", o => o.Lines)
        .Date("sent", o => o.Sent)
        .Searchable(o => o.Customer, o => o.Status)
        .Groupable("status");

    [Theory, MemberData(nameof(DataFixture.Providers), MemberType = typeof(DataFixture))]
    public async Task Filters_search_and_sorting_run_in_the_database(string provider)
    {
        var db = fixture.Db(provider).Db;
        var map = WebDataDatabase.Value(WebDataTables.Map<GridOrderRow>());
        WebDataDatabase.Value(await db.Admin.DropTableAsync(map.GetNames(db.NamingPolicy).Table));
        WebDataDatabase.Value(await db.Schema.SyncAsync([map], new SchemaSyncOptions { Force = true }));
        foreach (var row in new[]
        {
            new GridOrderRow { Id = 1, Customer = "Café Nord", Status = "open", Lines = 1, Sent = new(2026, 1, 1, 0, 0, 0, DateTimeKind.Utc) },
            new GridOrderRow { Id = 2, Customer = "Lund 100%", Status = "paid", Lines = 5, Sent = new(2026, 1, 2, 23, 59, 59, DateTimeKind.Utc) },
            new GridOrderRow { Id = 3, Customer = null, Status = "paid", Lines = 9, Sent = new(2026, 1, 3, 0, 0, 0, DateTimeKind.Utc) },
            new GridOrderRow { Id = 4, Customer = "INFO desk", Status = "closed", Lines = 20, Sent = new(2026, 3, 1, 0, 0, 0, DateTimeKind.Utc) }
        })
            WebDataDatabase.Value(await db.Repository<GridOrderRow>().InsertAsync(row));

        async Task<int[]> Ids(string query)
        {
            var ask = WebGridRequest.Parse(query, Columns.Rules);
            var rows = Columns.OrderBy(Columns.Where(db.AsQueryable<GridOrderRow>(), ask), ask).Skip(0).Take(ask.Size);
            var found = WebDataDatabase.Value(await rows.ToDataListAsync());

            // The same conditions on CL.Data's own builder, for the count.
            var count = Columns.Conditions(ask).Aggregate(db.Query<GridOrderRow>(), (q, condition) => q.Where(condition));
            Assert.Equal(found.Count, WebDataDatabase.Value(await count.CountAsync()));
            return [.. found.Select(o => o.Id)];
        }

        async Task Expect(string query, params int[] ids) => Assert.Equal(ids, await Ids(query));

        await Expect("?f.customer=NORD", 1);
        await Expect("?f.customer=%25", 2);
        await Expect("?f.customer=_");
        await Expect("?f.status=paid", 2, 3);
        await Expect("?f.lines=1.5..8.5", 2);
        await Expect("?f.sent=2026-01-01..2026-01-02", 1, 2);
        await Expect("?q=lund+paid", 2);
        await Expect("?sort=-lines", 4, 3, 2, 1);
        await Expect("?sort=-status,lines", 2, 3, 1, 4);
        await Expect("", 1, 2, 3, 4);
        await Expect("?group=status&sort=-lines", 4, 1, 3, 2);
        await Expect("?group=status&sort=-status,-lines", 3, 2, 1, 4);

        // The request's culture must not change what matches: Turkish lowers "I" to a dotless one.
        var before = CultureInfo.CurrentCulture;
        CultureInfo.CurrentCulture = CultureInfo.GetCultureInfo("tr-TR");
        try
        {
            await Expect("?f.customer=INFO", 4);
            await Expect("?f.customer=info", 4);
            await Expect("?q=INFO", 4);
        }
        finally
        {
            CultureInfo.CurrentCulture = before;
        }
    }
}
