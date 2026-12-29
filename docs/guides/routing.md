# Routing and results

Every WebLogic route is a real ASP.NET Core endpoint, so route templates, constraints, `405` with an
`Allow` header, HEAD, CORS policies and the ASP.NET output cache all work, and your own minimal APIs
or controllers can live next to WebLogic routes.

## Contributors

Routes (and widgets, forms, templates) come from `IWebContributor` implementations. A contributor's
registrations are staged and committed together: if `ContributeAsync` throws, nothing it staged is
registered. A contributor added by a plugin is removed again when the plugin unloads.

```csharp
public sealed class ShopPages(ProductCatalog catalog) : IWebContributor
{
    public Task ContributeAsync(WebContributionBuilder b, CancellationToken ct)
    {
        b.MapPage("/products/{slug}", async (r, ct) =>
        {
            var product = await catalog.FindAsync(r.GetRouteValue("slug")!, ct);
            return product is null
                ? WebResult.Status(404)
                : WebResult.Page("templates/product", product, new WebPageMeta { Title = product.Name });
        }).AllowAnonymous();

        var admin = b.MapGroup("/admin").RequireGroups("admin");
        admin.MapPage("/orders", OrdersAsync);
        admin.MapApi("/orders/{id:int}", OrderJsonAsync);
        return Task.CompletedTask;
    }
}

// Program.cs
web.AddContributor<ShopPages>(new WebContributorDescriptor { Id = "shop", Name = "Shop" });
```

| Method | Kind | Notes |
|---|---|---|
| `MapPage(pattern, handler, methods...)` | HTML page | Unauthenticated → redirect to `Security.LoginPath` with a safe `returnUrl` |
| `MapApi(...)` | JSON API | Unauthenticated → `401` ProblemDetails with `WWW-Authenticate` |
| `MapFragment(...)` | Partial HTML | For `data-wl-shell` swaps and widget refreshes |
| `MapSse(pattern, handler)` | Server-sent events | GET only |
| `MapFallback(handler)` | `{**path}` | Lowest order; still behind the full pipeline (CSRF included) |
| `MapGroup(prefix)` | Group | Settings set on a group apply to every route in it |

A handler is `(WebRequestContext request, CancellationToken ct) => ValueTask<WebResult>`.

## Route settings

On a route or a group:

| Setting | Effect |
|---|---|
| `AllowAnonymous()` | Opt out of the default "signed-in users only" (logged and shown in the explorer) |
| `RequireAuthenticated()`, `RequireGroups(...)`, `RequirePermissions(...)` | Built-in access rules (permissions support wildcards: `posts.*`) |
| `RequireAnyPermission(...)` | At least one of the listed permissions; each call adds a set that must be met (`RequirePermissions` needs all) |
| `EvictsCacheTags(...)` | After a successful POST/PUT/PATCH/DELETE (status below 400), evict these output/fragment cache tags |
| `RequirePolicy(name)` | A named policy (`web.AddAuthorizationPolicy`) |
| `RequireRecentSignIn(maxAge, methods...)` | Step-up: credentials proven recently (pages redirect with `reauth=1`, APIs 401) |
| `WithLoginPath(path)`, `WithAccessDeniedPath(path)` | Per-area sign-in and access-denied pages (pages only) |
| `WithCsp(c => ...)` | Extra Content-Security-Policy sources for these routes |
| `WithLayout(path)` | Default layout for page templates that declare none |
| `WithRateLimit(policy)` | A named rate-limit policy from `security.rateLimits.policies` |
| `WithBodyLimit(bytes)` | Request body limit for this route |
| `WithOutputCache(policy)` | Output cache policy (anonymous GET only; see [Caching](caching.md)) |
| `WithETag()` / `WithoutETag()` | Computed ETag and 304 for non-personal GET responses; overrides `cache.eTags` ([Caching](caching.md)) |
| `WithoutCompression()` | Never compress this route's responses |
| `AllowPersonalCompression()` | Compress even personal responses when `compression.enabled` is on (BREACH: only for content with no reflected input next to a secret) |
| `WithCors(policy)` | A CORS policy registered with `web.AddCorsPolicy` (or ASP.NET's `AddCors`); an unknown name stops startup. A policy that allows credentials is also trusted by the CSRF check on these routes |
| `AllowCrossSitePost()` | Webhooks: skip CSRF origin checks; requests without the site's cookies need no token (verify the sender with [`WebWebhookVerifier`](security-pipeline.md#webhooks)) |
| `WithoutCsrf()` | No CSRF checks at all, even with the session cookie: only for endpoints that authenticate every caller in the request (OAuth token endpoints, signed webhooks) |
| `WithMiddleware(middleware)` | Per-route `IWebMiddleware` |
| `WithName`, `WithDescription`, `WithTags` | Shown in the explorer |

Unknown policy names fail closed (the request is refused), not open.

## The request

`WebRequestContext` gives the handler:

- `Identity` (`WebIdentity`: user, scheme, groups, permissions, scopes, tenant) and `Security`.
- `GetRouteValue`, `GetQuery`, `GetQueryValues`, `GetHeader`, `GetCookie`, `ReadJsonAsync<T>`, `BindJsonAsync<T>`, `ReadBodyAsStringAsync`.
- `Session`: a lazy per-request session; nothing is stored until you write.
- `Auth`: sign-in helpers ([Authentication](authentication.md)).
- `Forms`: bind, prefill and render forms ([Forms](forms.md)).
- `Cache`: the fragment cache ([Caching](caching.md)).
- `GetRequiredService<T>()` for app services.

## Validated JSON bodies

`ReadJsonAsync<T>` only deserializes. `BindJsonAsync<T>` also checks the request and validates the
model with its DataAnnotations, so a JSON API needs no hand-written checks:

```csharp
public sealed class CreateOrder
{
    [Required, StringLength(100)]
    public string? Name { get; set; }

    public List<OrderLine> Items { get; set; } = [];
}

public sealed class OrderLine
{
    [Required]
    public string? Name { get; set; }

    [Range(1, 1000)]
    public int Quantity { get; set; }
}

b.MapApi("/api/orders", async (request, ct) =>
{
    var binding = await request.BindJsonAsync<CreateOrder>(ct);
    if (!binding.IsValid)
        return binding.ToProblem();

    var order = await orders.CreateAsync(binding.Model!, ct);
    return WebResult.Json(order, 201);
}, "POST");
```

| Request | `WebJsonBinding<T>` | `ToProblem()` |
|---|---|---|
| Content-Type is not JSON (`application/json` or `*+json`) | `StatusCode` 415, `weblogic.json.unsupported_media_type` | `415` problem |
| Body over the route's limit (`WithBodyLimit`, else `security.limits.maxBodyBytes`, default 1 MiB) | 413, `weblogic.json.too_large` | `413` problem |
| Empty body, `null`, or not valid JSON | 400, `weblogic.json.empty` / `weblogic.json.malformed` | `400` problem (no parser details) |
| A value of the wrong type (`"quantity": "many"`) | 400, `Errors["items[0].quantity"]` | `400` validation problem |
| DataAnnotations or `IValidatableObject` fail | 400, `weblogic.json.invalid`, `Errors`, `Model` set | `400` validation problem |
| Valid | `IsValid`, `Model` | — |

- **Error keys are JSON paths** in the route's JSON options (camelCase by default, `[JsonPropertyName]`
  respected): `name`, `address.city`, `items[1].name`, `lines[key].name`; `""` holds model-level
  results of `IValidatableObject`. The validation problem has the `errors` shape the JS client already
  reads (`HttpError.problem.errors`).
- **Nested objects, collections and dictionaries** are validated recursively (up to 32 levels; a cycle
  is walked once). Like DataAnnotations, an object's `IValidatableObject.Validate` and class-level
  attributes run only once its members are valid.
- **Unknown JSON properties are ignored**, and members the JSON contract skips (`[JsonIgnore]`) are
  neither bound nor validated.
- `[Required]` without its own message uses the localizable `forms.required` text, like form fields;
  other attributes use their DataAnnotations message, and `[Display(Name = ...)]` sets the label.
- Put attributes on properties. On a positional record write `[property: Required]`; prefer
  `[Required]` over the C# `required` keyword, whose failure is a plain `400` without field errors.

`WebJsonValidator` (a DI singleton) runs the same validation on any object:
`validator.Validate(model, jsonOptions)` returns the errors by JSON path.

## Results

| Result | Use |
|---|---|
| `WebResult.Page(template, model, meta, status)` | Render a theme template with its layout |
| `WebResult.Html`, `Fragment`, `Text`, `Json`, `Bytes`, `File` (ranges, ETag) | Raw responses |
| `WebResult.Redirect(url)` | Local URLs only; `ExternalRedirect` for an explicit absolute URL |
| `WebResult.Status`, `NoContent`, `Problem`, `ValidationProblem` | Status codes and RFC 7807 ProblemDetails |
| `WebResult.Problem(result.Error)` | A failed CodeLogic `Result`: the status follows the error's kind (`WebErrorStatus`); internal error messages are never sent |
| `WebResult.Sse(IAsyncEnumerable<...>)` | A server-sent event stream |
| `WebResult.Commands(...)` | Client commands (toast, replace, redirect, ...) |
| `FormResult.Success(message, redirect, data, commands)` | Form posts: JSON for the client, `303` for plain posts |
| `WebResult.FromAspNet(IResult)` | Return any ASP.NET Core `IResult` |

`WebPageMeta` sets the title, description, canonical URL, robots and Open Graph tags that
`{renderhead}` writes.

## Pagination

`WebPagination` does the page arithmetic and clamps what came from the query string; `WebPageLinks`
builds the links.

```csharp
b.MapPage("/posts", async (request, ct) =>
{
    var total = await posts.CountAsync(ct);
    var pagination = WebPagination.Create(WebPagination.ParsePage(request), pageSize: 20, total); // max page size 100
    var items = await posts.ListAsync(pagination.Skip, pagination.PageSize, ct);
    return WebResult.Page("templates/posts", new { items, pager = WebPageLinks.Build(request, pagination) });
}).AllowAnonymous();
```

- `Create(page, pageSize, totalItems, maxPageSize = 100)` clamps the page size to 1..max and the page
  to 1..`TotalPages` (an empty list is page 1 of 1). It exposes `HasPrevious`, `HasNext`, `Skip`,
  `FirstItem`, `LastItem`. `ParsePage` accepts digits only; anything else is page 1.
- `pagination.Apply(list)` pages an in-memory sequence into a `WebPagedResult<T>` (`Items`, `Pagination`).
- `WebPageLinks.Build(request, pagination, window = 2, parameter = "page")` returns `WebPagerLinks`:
  `PreviousUrl`, `NextUrl`, `FirstUrl`, `LastUrl` (null when there is no such page) and `Pages`
  (`Number`, `Url`, `IsCurrent`) around the current page. Every URL is the request's own local path
  (with path base) and keeps the other query values (filters, search, sort); keys and values are
  encoded and page 1 drops the parameter. `WebPageLinks.PageUrl(...)` builds a single link; the
  overloads that take a path refuse anything but a local path.

A table that sorts, searches and filters on the server is read with [`WebGridColumns<T>`](data-grids.md).

There is no pager directive; render it with a partial, for example `partials/pager.html`:

```html
<nav class="pager" aria-label="Pages">
  {if:model:pager.previousUrl}<a href="{model:pager.previousUrl}" rel="prev">Previous</a>{/if}
  {foreach:model:pager.pages as pg}
    {if:pg:isCurrent}<span aria-current="page">{pg:number}</span>{else}<a href="{pg:url}">{pg:number}</a>{/if}
  {/foreach}
  {if:model:pager.nextUrl}<a href="{model:pager.nextUrl}" rel="next">Next</a>{/if}
</nav>
```

## Sitemap and robots.txt

Off unless registered:

```csharp
builder.AddCodeLogicWebLogic(web => web
    .AddSitemap(o =>
    {
        o.ExcludePaths.Add("/login");                 // globs: /account/**
        o.RobotsText = "User-agent: *\nDisallow: /admin/\n";
    })
    .AddSitemapProvider<PostSitemap>());              // optional: dynamic pages (several allowed)

public sealed class PostSitemap(PostStore posts) : IWebSitemapProvider
{
    public async ValueTask<IReadOnlyList<WebSitemapEntry>> GetEntriesAsync(CancellationToken ct) =>
        [.. (await posts.PublishedAsync(ct)).Select(p => new WebSitemapEntry { Path = "/posts/" + p.Slug, LastModified = p.UpdatedAt })];
}
```

- `/sitemap.xml` lists every page route that is anonymous, answers GET, has no route parameters and no
  group, permission or policy requirement, then each provider's entries in registration order.
  `/_weblogic/*` routes, routes with `WithRobots("noindex…")`, routes tagged `.WithTags(WebSitemapOptions.ExcludeTag)`
  and `ExcludePaths` are left out;
  a provider entry that repeats a route is written once. `UseSitemapProvider<T>()` replaces the providers added
  before it.
- **Large sites.** Entries are written as they arrive, never collected. With more than `MaxEntries` (50,000) URLs,
  `/sitemap.xml` becomes a sitemap index pointing at `/sitemap-1.xml`, `/sitemap-2.xml`… of `MaxEntries` each. A
  provider with many pages implements `StreamEntriesAsync` and reads them page by page; its order must be stable,
  because files are cut by position:

  ```csharp
  public sealed class ProductSitemap(ProductStore products) : IWebSitemapProvider
  {
      public async IAsyncEnumerable<WebSitemapEntry> StreamEntriesAsync(WebSitemapRequest request, [EnumeratorCancellation] CancellationToken ct)
      {
          await foreach (var p in products.PublishedByIdAsync(request.TenantId, ct))
              yield return new WebSitemapEntry
              {
                  Path = "/p/" + p.Slug, Title = p.Name, LastModified = p.UpdatedAt,
                  Alternates = [new("en", "/p/" + p.Slug), new("da", "/da/p/" + p.Slug), new("x-default", "/p/" + p.Slug)],
                  Images = [p.ImageUrl]
              };
      }
  }
  ```

- `Alternates` become `xhtml:link rel="alternate" hreflang` (BCP 47 languages or `x-default`; local paths or https
  URLs on other domains), `Images` become `image:image` (local or https, at most 1000). `lastmod` is written when
  set; `changefreq` and `priority` only with `WriteChangeFrequencyAndPriority` (search engines ignore them).
- The XML is gzip-compressed for clients that accept it (`Gzip`, on).
- **Counting.** The number of entries (which decides between a list and an index, and which files exist) is counted
  once per tenant and base URL and reused for `CacheSeconds` (`WebSitemapService.GetListedCountAsync`); requests
  that arrive during a count share it. `/sitemap-{n}.xml` past the last file and `/sitemap?page=N` past the last page
  answer 404 from that count without reading the catalog. With `CacheSeconds = 0` every request counts.
- **Tenants.** Providers get `WebSitemapRequest` (tenant, base URL). For a tenant, URLs use the request's origin
  when it is one of the tenant's site origins (`IWebSiteOrigins`); otherwise `PublicBaseUrl`.
- **HTML sitemap.** `ServeHtml = true` serves a plain list of the pages at `HtmlPath` (`/sitemap`), `HtmlPageSize`
  links per page (`?page=2`), with `X-Robots-Tag: noindex, follow`. `HtmlTemplate = "templates/sitemap"` renders
  it with your theme (model: `entries` with `path`, `url`, `title`; `page`; `previous`; `next`).
- **IndexNow.** With `IndexNowKey` set, `/{key}.txt` is served and `IWebIndexNow.Submit(["/posts/new"])` tells
  IndexNow search engines (Bing, Yandex, Naver, Seznam…) about changed pages. URLs are gathered for
  `IndexNowDelaySeconds` (10), de-duplicated and posted to `IndexNowEndpoint` at most 10,000 at a time, through the
  `weblogic-indexnow` HTTP client. Only URLs on `PublicBaseUrl`'s host are sent; a failed post is logged.
- URLs are absolute from `PublicBaseUrl`, never the request's Host header. Provider paths must be
  local (`/posts/x`); anything else is skipped. Paths are percent-encoded and everything is XML-escaped.
  Without `PublicBaseUrl` the sitemap answers 404 and logs a warning.
- `/robots.txt` is `RobotsText` (default: allow everything) plus `Sitemap: {PublicBaseUrl}/sitemap.xml`, with
  groups for AI crawlers and a `Content-Signal` line from the `bots` settings
  ([Search engines and AI crawlers](bots.md)).
- All of these send `Cache-Control: public, max-age=3600` (`CacheSeconds`). Turn the sitemap or robots.txt off with
  `ServeSitemap` / `ServeRobots`. Do not also map your own `/sitemap.xml` or `/robots.txt`.

## The explorer

`/_weblogic/explorer` (and `/_weblogic/explorer.json`) lists every route with its kind, methods,
access rule, rate limit and cache policy, the anonymous routes, the security stages in order,
widgets, forms and loaded plugins. It is on in Development; in production it needs
`explorer.inProduction` and the `explorer.permission` permission.

## OpenAPI and API versions

`/_weblogic/openapi.json` is an OpenAPI 3.1 document of the site's API routes (`MapApi`), and
`/_weblogic/openapi/{version}.json` covers one API version. Both have the explorer's access rule. Pages, fragments,
WebLogic's own `/_weblogic` endpoints and routes marked `.ExcludeFromOpenApi()` are left out.

```csharp
var v1 = b.MapApiVersion("v1");            // routes under /api/v1, listed in openapi/v1.json
v1.MapApi("/orders/{id:guid}", GetOrder)
    .WithName("orders.get").WithDescription("Gets an order")
    .Produces<Order>().ProducesProblem(404);
v1.MapApi("/orders", CreateOrder, "POST")
    .Accepts<CreateOrderRequest>().Produces<Order>(201)
    .WithQueryParameter("dryRun", typeof(bool));
```

- Schemas are generated with `System.Text.Json`'s `JsonSchemaExporter` and the route's JSON options, so they
  match the JSON the route reads and writes (camelCase, enums as strings). Object types become components.
- Path parameters and their types come from the pattern (`{id:int}`, `{id:guid}`).
- Routes that need sign-in document `401` and `403` problems; a route with `Accepts<T>` documents a `400`
  validation problem. Access rules (groups, permissions, policies) are in the operation description.
- Security schemes match the registered handlers: the session cookie, API keys (`auth.apiKeys.headerName`) and
  bearer tokens.
- The document is cached until the routes or the configuration change.

### Deprecating

```csharp
var v1 = b.MapApiVersion("v1").Deprecated(
    since: new DateTimeOffset(2026, 6, 1, 0, 0, 0, TimeSpan.Zero),
    sunset: new DateTimeOffset(2027, 1, 1, 0, 0, 0, TimeSpan.Zero),
    link: "https://example.com/docs/migrate-to-v2");
```

Every response of a deprecated route carries `Deprecation: @<unix time>` (RFC 9745), `Sunset` (RFC 8594) and
`Link: <…>; rel="deprecation"`; the OpenAPI operation is marked `deprecated`. WebLogic does not refuse calls after
the sunset date: remove the routes when you are ready.

## Minimal APIs alongside

Endpoints you map yourself still pass the request-level stages (forwarded headers, hosts, HTTPS, IP
rules, global rate limit, authentication; `HttpContext.User` is set) and get hardened responses. The
route-level stages (authorization, CSRF, body limits) only know WebLogic routes, so protect your own
endpoints with ASP.NET's `[Authorize]`/`RequireAuthorization()` (the `WebLogic` authentication scheme
replays the WebLogic identity) or, simpler, map them through a contributor.
