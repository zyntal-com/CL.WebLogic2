# Performance

## Measured

The StarterWebsite in Production mode, Release build, Kestrel on loopback, 32 concurrent connections,
measured with `tools/CL.WebLogic.LoadTest` on a developer workstation (numbers vary a lot with the
machine; compare only within one run):

| Request | Requests/s | p50 | What it exercises |
|---|---|---|---|
| `/_weblogic/health/live` | ~130,000 | 0.13 ms | Full pipeline, trivial endpoint |
| `/assets/site.css` | ~190,000 | 0.11 ms | Asset resolution and in-memory small files |
| `/nope` (themed 404) | ~150,000 | 0.13 ms | Fallback, themed error page |
| `/cache` (output-cached) | ~220,000 | — | Output cache hit, security stages still run |
| `/account/login` (with cookies) | ~50,000 | 0.19 ms | Template render, form render, CSRF token |
| `/forms` (with cookies) | ~18,000 | 0.36 ms | A large form: 15 field types, options, repeater, schema JSON |

First visits without cookies are slower (a pre-session CSRF cookie is created and DataProtection-protected
per request); with the global rate limit on, the load tool's single client is limited long before these
numbers, which is the point of the limit.

## What is cached

- Compiled templates (re-checked at most every `theme.templateChangeCheckSeconds`), including whether
  optional templates (field overrides, error pages) exist.
- Asset resolution (2 s) and file content for assets up to 256 KB.
- Output buffers: pages render through pooled builders (a layout appends the page body and sections without an
  intermediate string) and `PageResult` writes the buffer to the response as UTF-8 without a final string copy, so a
  render allocates a few small objects instead of copying the page once per layer.
- Form definitions per model type, the client bundle (precompressed), JSON serializer options.
- Security settings compiled once per configuration (CIDR sets, CSP template, policies).
- Permissions are resolved only when a rule needs them; sessions are only loaded when used.

## Tuning

- `theme.templateChangeCheckSeconds: 0` for immutable themes.
- Use the output cache for anonymous pages and the fragment cache for expensive parts of personalized
  pages.
- `compression.enabled: true` compresses anonymous, non-personal responses with Brotli/gzip when no
  proxy does it for you; `cache.eTags` (or `WithETag()` per route) adds ETags and 304s for pages and
  JSON. Both are off by default and skip personal responses ([Caching](caching.md)).
- Keep `security.audit.recordAllRequests` off unless you need it; the sink runs in the background but
  every request still allocates an entry.
- Turn `security.reputation` to background mode (default) so DNS lookups never block requests.

## Browser and CDN hints

- **Speculation Rules.** HTML pages carry `Speculation-Rules: "/_weblogic/speculation-rules.json"`, so supporting
  browsers fetch same-site links when the pointer rests on them (`performance.speculationRules`: `prefetch`,
  `prerender` or `off`; `performance.speculationEagerness`: `conservative`, `moderate` or `eager`). Excluded: links
  with a query string, sign-out, `/account/*`, `/admin/*`, `/_weblogic/*`, `rel="nofollow"`, `download`,
  `target=_blank`, `data-no-speculate` and the patterns in `performance.speculationExclude`. The rules come from a
  file, so the CSP needs no inline-script allowance. Only GET links are followed; forms are never submitted. With
  `prerender`, check that pages do nothing on load that must only happen when a person sees the page (counters,
  analytics without the prerendering check).
- **Preload hints.** The stylesheets and fonts a page writes with `{asset:}` are announced as `Link: <…>; rel=preload`
  (`performance.preloadHints`, at most `performance.maxPreloadHints`). Kestrel cannot send `103 Early Hints`, but
  CDNs such as Cloudflare turn these headers into 103 responses for the next visitors.
- **CDN tags and stale-while-revalidate**: [Caching](caching.md#cdns).

## Static export

`WebStaticExporter.ExportAsync(client, paths, folder, ct)` writes public pages of a running site to plain files
for a static host or CDN:

```csharp
using var client = new HttpClient { BaseAddress = new Uri("http://localhost:5000") };
var result = await WebStaticExporter.ExportAsync(client, ["/", "/about", "/blog"], "out", ct);
// result.Pages, result.Assets, result.Skipped (path -> reason)
```

- Pages are fetched anonymously; a page that sets a cookie, carries a CSRF token, or is `private`/`no-store` is
  skipped, so nothing personal ends up in a static file.
- Paths are checked as sent and percent-decoded (the form written to disk). One that is not a plain site path or
  would leave the output folder (`/a/%2e%2e/x.png`, `%5c`, `%3A`) is listed in `result.Skipped`; it never stops
  the export.
- Nonces are removed and the Content-Security-Policy is rewritten: the page's inline scripts and styles are allowed
  by their SHA-256 hashes and same-site files by `'self'` (`'strict-dynamic'` is dropped). No per-request value is
  baked into the files.
- Security headers go to `_headers` (Netlify and Cloudflare Pages read it) and `headers.json` (path → headers) for
  other hosts and CDN rules. Serve the folder without them and the pages lose their CSP.
- Files the pages use (`src`/`href`, files a stylesheet references, preload hints, the speculation rules) are copied,
  at most 5000. Forms, sign-in and anything per visitor still need the live site.

## Load tool

```bash
dotnet build tools/CL.WebLogic.LoadTest -c Release
dotnet tools/CL.WebLogic.LoadTest/bin/Release/net11.0/CL.WebLogic.LoadTest.dll \
    --duration 10 --concurrency 32 --header "Cookie: wl_pre=..." http://127.0.0.1:5000/ http://127.0.0.1:5000/forms
```

It reports requests per second, p50/p95/p99 latency and the status codes per URL. Disable
`security.rateLimits.globalEnabled` on the instance under test, or the global limit will answer `429`.

## Template allocation tuning

Pages without a layout skip layout bookkeeping collections. Argument-free partials use an
immutable empty parameter map; they still receive no parameters from their caller. CSS value
sanitization validates the original text without copying accepted values into a temporary buffer.
These changes reduce allocations; they do not establish a general throughput improvement.
