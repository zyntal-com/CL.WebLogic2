# Upgrading to 5.1

WebLogic 5.1 changes several defaults and APIs to make sites safer and simpler to configure. 5.0 was an
early release, so 5.1 breaks things on purpose. If your packages use a range such as `[5.0, 6.0)`, pin
`5.0.*` until you have gone through this page.

Every removed setting is reported at startup with the name of its replacement.

## Breaking changes

### `security.csrf.trustedOrigins` is replaced by `siteOrigins` and CORS policies

Before 5.1 one global list was trusted for unsafe requests on every route, and the same origins often had to
be repeated in `auth.passkeys.origins` and `realtime.allowedOrigins`.

- **Your own origins** (`www`, an admin subdomain, an old domain) go in the top-level `siteOrigins`. Together
  with `PublicBaseUrl`'s origin they are trusted for CSRF, passkeys and realtime. Only `https` origins are
  accepted (`http://localhost` for development).
- **Other applications** (a SPA on another origin that sends cookies) get a CORS policy. Its origins are
  trusted for CSRF **only on the routes that use the policy**:

```csharp
web.AddCorsPolicy("spa", p => p.WithOrigins("https://app.example.com").AllowCredentials().WithMethods("GET", "POST"));
b.MapGroup("/api/spa").WithCors("spa");
```

```json
// before
{ "security": { "csrf": { "trustedOrigins": ["https://www.example.com"] } } }
// after
{ "siteOrigins": ["https://www.example.com"] }
```

Startup fails while `trustedOrigins` has entries. A route that names a CORS policy that is not registered now
stops startup too (before, it silently got no CORS headers). Register policies with `web.AddCorsPolicy`; a
policy that allows credentials must list its origins by name.

### Trusted Types are enforced

The Content-Security-Policy now contains `require-trusted-types-for 'script'; trusted-types weblogic`. The
WebLogic client is ready for it. Your own scripts that assign strings to `innerHTML`, `outerHTML`,
`insertAdjacentHTML`, `DOMParser` or `document.write` now throw. Either:

- use `WebLogic.dom.parseHtml` / `swap` for markup your server rendered, or `WebLogic.dom.el` for data;
- create your own policy and list it: `security.headers.trustedTypesPolicies: ["my-app"]`;
- or roll out gradually with `security.headers.trustedTypes: "report-only"` (or `"off"`).

`parseHtml` and `swap` now also remove inline event handlers (`on*`) and `javascript:`/`vbscript:`/`data:`
URLs, in addition to scripts.

### Realtime tickets open one connection

A ticket from `POST /_weblogic/realtime/ticket` is spent by the first connection. Clients that use tickets
(other origins, native apps) fetch a new ticket for every connection, reconnects included. The tickets are
spent through `IWebOneTimeUseStore`, so in a cluster register a shared store (the database stores include one).

### The HTML sanitizer drops `class`

`|sanitize` and `IWebHtmlSanitizer` no longer keep `class` attributes, so user HTML cannot borrow the site's CSS
classes for overlays or stretched links. Class names starting with `language-` (code blocks) are kept. To keep
your editor's classes, give them a prefix and allow it, list exact names in `AllowedClasses` (a few framework or icon
classes your editor writes as they are), or (only for trusted authors) allow every class:

```csharp
web.UseSanitizerOptions(new WebHtmlSanitizerOptions
{
    AllowedClassPrefixes = new HashSet<string> { "language-", "ugc-" },
    AllowedClasses = new HashSet<string> { "small", "bi" }
});
```

### Confirmed e-mail is required for password sign-in

`auth.requireConfirmedEmail` is now `true`. Accounts that have an e-mail address cannot sign in with their
password until the address is confirmed; accounts without an address are not affected. Mark addresses your app
verified itself with `EmailConfirmed = true` when registering, or set the option back to `false`.

### JWT and discovery code moved into the core

`WebJwt`, `WebJsonWebKey`, `WebJwtValidator`, `WebJwtValidationParameters`, `WebOidcMetadata` and
`WebOidcConfiguration` moved from `CodeLogic.WebLogic.ExternalLogins` (namespaces `CL.WebLogic.ExternalLogins.Jwt`
and `.OAuth`) to the core namespace `CL.WebLogic.Security.Jose`.

- `WebJwtValidator` refuses tokens typed `at+jwt` (access tokens) when it checks ID tokens. Set
  `AllowedTypes` and `CheckAuthorizedParty = false` on `WebJwtValidationParameters` to check access tokens.
- Discovery documents and key sets are fetched with the named client `WebOidcMetadata.HttpClientName`
  (`weblogic-oidc`). If you configured a proxy for `WebExternalLoginHttp.ClientName`, configure this client too.

### Sitemaps

- `changefreq` and `priority` are no longer written unless `WriteChangeFrequencyAndPriority = true`.
- `MaxEntries` is now the size of one sitemap file: past it, `/sitemap.xml` is a sitemap index and the rest is
  served from `/sitemap-{n}.xml`, instead of being dropped.
- Several providers can be registered: `AddSitemapProvider<T>()` adds one, `UseSitemapProvider<T>()` replaces all
  earlier ones. `NullSitemapProvider` is no longer registered.
- `IWebSitemapProvider.GetEntriesAsync` is unchanged; large providers can implement `StreamEntriesAsync` instead.
- `WebSitemapService.BuildSitemapAsync` is gone: use `StreamEntriesAsync`, `WriteUrlSetAsync` or `GetEntriesAsync`.

### Crawlers

- Requests whose User-Agent names a known crawler (Googlebot, Bingbot…) from a public address that provably is not
  the crawler's get 403 (`bots.refuseFakeCrawlers`). Behind a proxy, set up `security.forwardedHeaders` first; to
  keep the old behaviour, set `bots.refuseFakeCrawlers` to false.
- Verified crawlers share one rate-limit bucket per crawler (`bots.verifiedPermitsPerMinute`, 600) instead of the
  per-IP limit.
- Routes that need sign-in and `/_weblogic/*` now send `X-Robots-Tag: noindex, nofollow`.
- A new security stage, `bot-verification`, runs between `reputation` and `global-rate-limit`. A custom stage
  with that name must be renamed.

### Template words

- `and`, `or` and `not` are now words in conditions: `{if:not}` or `{if:model:a and}` no longer parse, and a
  condition on a model property literally named `and`, `or` or `not` must be written `{if:model:not}`.
- `block`, `extends` and `theme` can no longer be `foreach` aliases, and `theme:` is a scope (`{theme:name}` reads a
  theme setting); use `{model:theme.x}` for a model property called `theme`.
- `ThemeTemplateLoader.Invalidate(path)` also drops templates that extend `path`.

### Testing clock

`ManualTimeProvider` now runs the timers it creates: `Task.Delay(…, clock)`, `PeriodicTimer` and timed
cancellation wait until `Advance` reaches them, instead of running on the wall clock. A test that relied on
such a delay passing in real time must call `clock.Advance(...)`.

### Smaller changes

- The output cache varies by the `Origin` header, so a cached CORS response is not served to another origin.
- The theme asset memory cache is limited to 64 MB in total (`ThemeAssetResolver.MaxCachedBytes`).
- Readiness reports unhealthy when country rules are configured but CL.NetUtils GeoIP is not available.

## New

- OpenID Connect provider add-on `CodeLogic.WebLogic.Identity` ([Identity provider](identity-provider.md)).
- CMS add-ons `CodeLogic.WebLogic.Cms` and `CodeLogic.WebLogic.Cms.Data` ([CMS](cms.md)). A site with its own content
  tables can keep them; the CMS adds `wl_cms_*` tables and routes under each content type's `PathPrefix`, `/_cms/preview`
  and `/api/cms/v1`.
- `IWebOutboundSender` for webhooks and other server-to-server calls (https, public addresses only, retries, circuit
  breaker; `outbound` settings).
- Realtime connections close when the user's security stamp changes or the OAuth grant behind their token is revoked.

- `web.AddJwtBearer(new WebJwtBearerOptions { Authority = "https://login.example.com", Audience = "https://api.example.com" })`
  accepts JWT access tokens from any OpenID Connect issuer, with no app-written validator
  ([Authentication](authentication.md#bearer-tokens-aspnet-schemes-trusted-headers)).
- `WebTestTokenIssuer` in `CodeLogic.WebLogic.Testing` is an in-memory issuer for testing such APIs.
- `IWebSiteOrigins` (`web.UseSiteOrigins<T>()`) decides the site's origins, for example per tenant.
