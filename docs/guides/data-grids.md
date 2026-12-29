# Server-side data grids

A data table that is too long to send whole asks the server for one page at a time. `CL.WebLogic` reads that
request against an allow-list of your own and applies it to your query. It works with any grid that speaks the
format below, such as the `data-wui="grid"` table of [WebLogic.UIKit](web-ui-kit.md) with `data-mode="server"`.

Namespaces: `CL.WebLogic.Grids.Services` (`WebGridColumns<T>`) and `CL.WebLogic.Grids.Models` (the request,
the rules, the filters).

## A list in memory

Say which columns there are once, then answer each request with a `WebPagedResult`:

```csharp
static readonly WebGridColumns<Order> Columns = new WebGridColumns<Order>(defaultPageSize: 25, maxPageSize: 100)
    .Key(o => o.Id, descending: true)          // no two rows share it: always the last level of sorting
    .Sortable("id", o => o.Id)
    .Text("customer", o => o.Customer)         // "contains" filter, sortable
    .Number("amount", o => o.Amount)           // range filter, sortable
    .Date("date", o => o.Date)                 // DateOnly or DateTime
    .Choices("status", o => o.Status, "open", "paid", "late")
    .Searchable(o => o.Customer, o => o.City)  // what ?q= looks in
    .Groupable("status");                      // what ?group= may name, among the sortable columns

builder.MapApi("/grid/orders", (request, ct) =>
{
    var ask = Columns.Read(request);
    var mine = orders.Where(o => o.Owner == request.Identity.UserId);   // who may see what: your job, before counting
    return ValueTask.FromResult<WebResult>(WebResult.Json(Columns.Page(mine, ask)));
});
```

A route needs a signed-in visitor unless you say `.AllowAnonymous()`.

## A database

`Page` runs the query while you wait, so with a database take the steps apart and use your provider's
asynchronous calls. With CodeLogic.Data:

```csharp
var ask = Columns.Read(request);

var count = db.Query<Order>().Where(o => o.Owner == userId);
foreach (var condition in Columns.Conditions(ask))           // search and filters, one predicate each
    count = count.Where(condition);
var total = await count.CountAsync(ct);                      // Result<long>: check it
var page = ask.Paginate(total.Value);                        // clamps the page, gives Skip and PageSize

var mine = db.AsQueryable<Order>().Where(o => o.Owner == userId);
var rows = await Columns.OrderBy(Columns.Where(mine, ask), ask)
    .Skip((int)page.Skip).Take(page.PageSize)
    .ToDataListAsync(ct);                                    // Result<List<Order>>: check it
return WebResult.Json(new WebPagedResult<Order>(rows.Value!, page));
```

`Where` and `OrderBy` are ordinary LINQ over `IQueryable<T>`, and `Conditions` gives `Expression<Func<T, bool>>`
values, so other providers can use them too. They put no text from the request into a query: column names are
looked up in your list, and values are captured variables, which providers send as parameters.

## Writing the query yourself

Without LINQ, declare only the rules and read the request against them:

```csharp
static readonly WebGridRules Rules = new WebGridRules { DefaultPageSize = 25, MaxPageSize = 100 }
    .Sortable("customer", "amount", "date")
    .Text("customer")
    .Number("amount")
    .Date("date")
    .Choices("status", "open", "paid", "late")
    .Groupable("status");

var ask = WebGridRequest.Read(request, Rules);   // ask.Sort, ask.Group, ask.Search, ask.Filters, ask.Size
```

Every `ask.Sort[i].Column` and `filter.Column` is one of your own names, but still map each to a column name
written in your code, and pass every value as a parameter. Escape `%`, `_` and the escape character in a `LIKE`.

```csharp
foreach (var filter in ask.Filters)
{
    switch (filter)
    {
        case WebGridTextFilter text: /* text.Column, text.Text */ break;
        case WebGridNumberFilter range: /* range.Min, range.Max (either may be null), both included */ break;
        case WebGridDateFilter days: /* days.From, days.To (either may be null), whole days */ break;
        case WebGridChoiceFilter picked: /* picked.Values */ break;
    }
}
```

Handle every filter you declared: one that is skipped shows more rows than were asked for. With `Groupable`,
`ORDER BY` `ask.Group` first, descending only if `ask.Sort` names it so.

## The query format

```
GET /grid/orders?page=2&size=25&sort=amount,-date&group=status&q=lund&f.customer=nord&f.amount=100..500&f.date=2026-01-01..2026-12-31&f.status=open,paid
```

| Parameter | Value |
| --- | --- |
| `page` | 1 or more, digits only. A page past the end becomes the last one; a number too large to read is page 1. |
| `size` | rows per page, digits only, at most the largest allowed |
| `sort` | column names with commas, first level first; `-` before a name means descending; at most 4 levels |
| `group` | the column the rows are grouped by; it is sorted first, see [Groups](#groups) |
| `q` | search text, at most 100 characters |
| `f.<column>` (text) | the text the column must contain, at most 100 characters |
| `f.<column>` (number) | `min..max`, `min..` or `..max`; both ends included; digits with `-` and `.` only (`-12.5`) |
| `f.<column>` (date) | `from..to`, `from..` or `..to`, days as `yyyy-MM-dd`; the last day counts whole |
| `f.<column>` (choices) | one or more of the listed values with commas |

Values are percent-encoded as in any query string (`URLSearchParams` does it). The server decides what kind a
column's filter is. A parameter that appears twice counts once, the first time.

The grid chooses the control of a filter from its own header, so each `<th>` must say the same kind as the server
declares. A `Number` column needs `data-type="number"` or `"money"` (or `data-filter="number"`), a `Date` column
`data-type="date"` (or `data-filter="date"`), a `Choices` column `data-type="badge"` or `"icon"` (or
`data-filter="choices"`, with the values in `data-format` or `data-choices`), and a `Text` column is the default.
If they differ, the server cannot read the value and leaves the filter out: all rows show while the grid marks the
filter as on.

The answer of `WebResult.Json` for a `WebPagedResult`:

```json
{ "items": [ { "id": 1, "amount": 860 } ], "pagination": { "page": 2, "pageSize": 25, "totalItems": 1248, "totalPages": 50 } }
```

## Groups

A grid with `data-group` or `data-grouping` sends `group=<column>`. Allow it with `Groupable` (on
`WebGridColumns<T>` the column must be declared sortable first). `OrderBy` and `Page` then sort by that column
before everything else, so the rows of a group lie together across pages; `sort` gives its direction if it names
the column. Without `Groupable`, `group` is ignored and the group heads repeat from page to page.

The grid only has one page, so send the count and the totals of whole groups with it, keyed by the value as the rows
carry it. Count the groups of all the rows that match, not of the page. In memory, inside the same handler:

```csharp
var found = Columns.Where(mine, ask);
var page = Columns.Page(mine, ask);
var groups = ask.Group == "status"
    ? found.GroupBy(o => o.Status).ToDictionary(g => g.Key, g => new { count = g.Count(), totals = new { amount = g.Sum(o => o.Amount) } })
    : null;
return ValueTask.FromResult<WebResult>(WebResult.Json(new
{
    page.Items,
    page.Pagination,
    totals = new { amount = found.Sum(o => o.Amount) },   // for data-total in the footer
    groups
}));
```

With a database, ask it for these sums with its own grouped query over the same conditions.

## What is left out

The request can be written by anybody, and reading it never fails:

- A sort name, group name or filter column that is not declared is ignored.
- A filter that cannot be read (`f.amount=abc`, a single number without `..`, a date in another form) is ignored
  as a whole. So is a choices filter where no value is a listed one; unlisted values among listed ones are dropped.
- An empty text filter or search is no filter. Control characters in them become spaces.
- A range that ends before it begins is kept, and matches nothing.

A filter only narrows what the visitor already may see. Restrict the rows to that first, and check again on the
server before acting on any row the browser names.

## How matching works

- Search splits `q` at white space (also the no-break and ideographic spaces); every word (the first 8) must be in at least one `Searchable` text.
- Search and text filters ignore the case of letters by comparing lower-case forms, the same for every request
  culture. How accents and other languages' letters compare is up to the database.
- SQLite lowers only the letters A to Z. There, a stored capital such as `Æ`, `Ø` or `É` is never matched by a text
  filter or search, whatever is typed. For such data, keep a lower-cased copy in a column of its own (written with
  `ToLowerInvariant()`) and filter and search that one.
- `LIKE` on a lower-cased column cannot use an ordinary index. On a large table, search a column made for it, or
  write the query yourself.
- A `DateTime` column is compared with midnight of the stored values' own clock: UTC days for stored UTC times.
- Choices can stand for values of any type, such as an enum:
  `.Choices("state", o => o.State, new Dictionary<string, State> { ["open"] = State.Open })`.
- `Choices` with a list of words makes a sortable column; `.Choices("status", o => o.Status, false, "open", "paid")`
  does not.
- A choice word cannot hold a comma. For names that do, send a short key and map it.
