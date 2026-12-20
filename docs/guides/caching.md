# Caching

Two layers: the **output cache** stores whole responses, the **fragment cache** stores the result of
expensive work inside a handler. Both evict by tag.

## Output cache

WebLogic uses ASP.NET Core's output cache, placed **after** the route-level security stages, so a
cached page is still authorized and rate-limited on every request.

```csharp
web.AddOutputCachePolicy("pages", p => p.Tag("pages").Expire(TimeSpan.FromMinutes(10)));

b.MapPage("/", HomeAsync).AllowAnonymous().WithOutputCache("pages");
```

WebLogic's policy refuses to look up or store a response when:

- the visitor is signed in, or sent a session cookie,
- the handler set a cookie, used the CSRF token or wrote the session,
- the status is not 200, or the method is not GET/HEAD.

Cache keys vary by host, scheme, path base and path (case-sensitive: `/u/Ada` and `/u/ada` are different entries),
by tenant automatically, by the theme when an `IWebThemeSelector` picks another one
([Templates](templates.md#choosing-the-theme-per-request)), by the request culture when
[localization](localization.md) is enabled, and by the `X-Requested-With`, `Accept` and `Origin` headers. So a cached
page never contains another user's data or a CSRF token.

Your part of a policy (`configure` in `AddOutputCachePolicy`) runs between WebLogic's policy and a guard that applies
these rules again, so it can add rules (tags, expiry, `SetVaryByQuery`, more headers) but not take any away: a custom
policy that turns storage back on, `SetVaryByHost(false)` or a replaced header list does not make a personal response
shareable. Policies you register with ASP.NET directly (`AddOutputCache(o => o.AddPolicy(...))`) do not get either
WebLogic policy; use `web.AddOutputCachePolicy` for WebLogic routes. A page that renders `{form:...}` includes a token and is therefore not cached; buttons and
scripts on cached pages can still post through the client (`WebLogic.http.post`, `data-wl-action`),
which fetches a token from `/_weblogic/csrf` when it needs one.

Every response from the output cache gets a CSP nonce of its own: the nonce the page was rendered with is
rewritten in the HTML on the way out (same length, so `Content-Length` holds), and the Content-Security-Policy
names the new one. Visitors never share a nonce. A copy kept by a CDN or proxy is the exception: it
replays the nonce it stored, so keep `Cache-Control: public` lifetimes short for pages that rely on nonces.
Because the body changes on every hit, an ETag on such a page also changes every time.

Evict with `IWebCacheInvalidator.EvictTagsAsync(["pages"], ct)`, for example after publishing a post, or let the
write routes do it: `.EvictsCacheTags("pages")` on a route or group evicts the tags after every successful unsafe
request (POST, PUT, PATCH, DELETE answered below 400).

Concurrent misses for the same page each render it (no request locking): with locking, a waiting request failed
when the first visitor went away.
For several nodes, register a shared `IOutputCacheStore` (ASP.NET) on your cache server.

### CDNs

With `performance.cdnCacheTags`, a response stored in the output cache also carries its tags as `Cache-Tag`
(Cloudflare, comma-separated) and `Surrogate-Key` (Fastly, space-separated), so a CDN in front can purge by the same
tags. Register a purger to call the CDN's API whenever tags are evicted:

```csharp
web.AddCdnPurger<CloudflarePurger>();   // IWebCdnPurger.PurgeTagsAsync(tags, ct)
```

A purger that throws is logged; the local eviction still happens. `performance.staleWhileRevalidateSeconds` adds
`stale-while-revalidate` to public, cacheable responses, so a CDN or browser can show the old copy while it fetches
the new one.

## ETags for pages and JSON

Off by default. Turn it on per route, or for every page, fragment, API and fallback route with
`cache.eTags: true` (a route can then opt out with `WithoutETag()`):

```csharp
b.MapPage("/blog/{slug}", PostAsync).AllowAnonymous().WithETag();
b.MapApi("/api/menu", MenuAsync).AllowAnonymous().WithETag();
```

The body of GET/HEAD requests is buffered (up to `cache.eTagMaxBytes`, 1 MB; larger bodies stream
without an ETag). When the answer is a 200 without its own ETag, WebLogic adds a weak ETag (`W/"…"`, the first
128 bits of the body's SHA-256) and `Cache-Control: no-cache` if the handler set none, so browsers
revalidate every time. A matching `If-None-Match` gets a `304` without a body. The handler still runs
(or the output cache answers): ETags save bandwidth, not server work.

Personal responses never get an ETag, by the same rules as the output cache: signed-in or `Authorization`
requests, a session cookie, a waiting flash message, cookies set, a CSRF token issued, the session
loaded or written, or `Cache-Control: private`/`no-store`. The check is in `WebResponsePrivacy`, shared
by the output cache, ETags and compression. Do not use `WithETag()` on routes that stream (flush
partial output); SSE and asset routes are never buffered, and assets keep their own ETags.

## Compression

Off by default. `compression.enabled: true` turns on Brotli and gzip (ASP.NET Core's response
compression, level `compression.level`, `fastest` by default) for HTML, CSS, JavaScript, JSON, XML,
SVG and `compression.mimeTypes`.

Compressing a secret next to attacker-controlled input leaks the secret through the response size
(BREACH). WebLogic therefore never compresses a personal response (the rules above: signed in, session,
CSRF token, cookies). Anonymous pages and public JSON are compressed, signed-in pages are not. Theme and
plugin asset routes are static files and are compressed for everyone. A route whose personal responses hold no secret next to reflected input may opt in with
`AllowPersonalCompression()`; `WithoutCompression()` turns compression off for a route. Compression
runs outside the output cache, so cached entries are stored uncompressed and compressed per request.

The client bundle is already precompressed and keeps its own `Content-Encoding`; it is never compressed
twice. If a reverse proxy or CDN compresses for you, leave this off.

## Fragment cache

```csharp
var report = await request.Cache.GetOrAddAsync("sales:daily", async ct =>
{
    return await BuildReportAsync(ct);
}, TimeSpan.FromMinutes(5), ["sales"], ct);
```

- Concurrent callers for the same key share one factory run (stampede protection).
- Stale-while-revalidate: with `new WebFragmentCacheOptions { Duration = …, StaleFor = TimeSpan.FromMinutes(10) }`
  (`request.Cache.GetOrAddAsync(key, factory, options, ct)`), a value older than `Duration` is still returned at once
  while one background call refreshes it; a failed refresh keeps the old value until `Duration + StaleFor`. Evicting
  a tag removes the value outright, so nobody sees content that was evicted. A failed background refresh is logged.
- A factory can outlive the request that started it: other callers wait for it, and a stale refresh runs after the
  response was sent. So a factory must not capture the request's token or its scoped services (a database context
  from the request would be disposed). Use the token the factory receives, and when it needs scoped services use the
  overload that gives it a DI scope of its own:

  ```csharp
  var menu = await request.Cache.GetOrAddAsync("menu", (services, ct) =>
      services.GetRequiredService<MenuRepository>().LoadAsync(ct), options, ct);
  ```

  If another caller's factory is cancelled or hits a disposed service anyway, the callers waiting for it run their own
  factory instead of failing.
- Entries expire by time and are evicted by tag through the same `IWebCacheInvalidator`.
- The default `MemoryFragmentCache` is bounded (`cache.fragmentMaxEntries`). Supply a shared one with
  `web.UseFragmentCache<T>()` (`IWebFragmentCache`) when nodes must agree.
- Keys are scoped to the tenant and, with localization enabled, to the request culture. Include the
  user in the key when the content depends on them.

## Static files

Theme assets get an ETag and `Cache-Control: max-age` (`theme.assetCacheSeconds`); fingerprinted
`{asset:}` URLs and the client bundle are immutable. Small files are kept in memory. Small text files (CSS,
JavaScript, SVG, JSON…) are also compressed once (Brotli quality 5, gzip optimal) and served as Brotli or gzip to
browsers that accept it (`Vary: Accept-Encoding`); all of it shares the asset cache's 64 MB budget, and when it is
full, some entries are dropped to make room (the cache is not emptied). Asset paths match file names exactly, letter case
included, on every platform: on Windows and macOS `/assets/App.js` is a 404 for `app.js`, as it is on Linux.

To serve theme assets from a CDN or bucket instead, upload the assets folder there (for example from the theme's CI)
and set `theme.assetsBaseUrl` to its absolute URL. `{asset:}` then writes `{assetsBaseUrl}/{path}?v={fingerprint}`,
and the origin is added to the CSP's `script-src`, `style-src`, `font-src` and `img-src`. The site keeps serving the
folder at `theme.assetsUrlPrefix`, so hard-coded `/assets/…` links and plugin assets still work. Give the uploaded
files a long `Cache-Control` (the `?v=` changes with each file), and allow your site's origin in the bucket's CORS
rules: browsers fetch module scripts and fonts with CORS.
