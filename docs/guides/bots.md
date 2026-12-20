# Search engines and AI crawlers

WebLogic tells crawlers what they may do (`robots.txt`, `X-Robots-Tag`, `Content-Signal`), gives AI agents a
readable version of the site (`llms.txt`, Markdown pages), and checks that a request claiming to be a crawler comes
from it.

## robots.txt

`web.AddSitemap(...)` serves `/robots.txt` ([Routing](routing.md#sitemap-and-robotstxt)). The `bots` settings add
groups for AI crawlers in front of the site's own `RobotsText`:

```json
"bots": {
  "aiTraining": "disallow",   // GPTBot, ClaudeBot, Google-Extended, Applebot-Extended, CCBot, Bytespider…
  "aiSearch": "allow",        // OAI-SearchBot, Claude-SearchBot, PerplexityBot
  "aiUserFetch": "allow",     // ChatGPT-User, Claude-User, Perplexity-User: fetches for a person asking now
  "contentSignals": true
}
```

```
# AI training crawlers (bots.aiTraining): disallowed
User-agent: GPTBot
User-agent: ClaudeBot
…
Disallow: /

User-agent: *
Content-Signal: search=yes, ai-input=yes, ai-train=no
Disallow: /search

Sitemap: https://example.com/sitemap.xml
```

- The crawler tokens come from the bot catalog: `Bots/Data/bots.json`, updated with WebLogic releases. Point
  `bots.catalogPath` at a file in the same format to use your own list.
- `contentSignals` adds the `Content-Signal` line ([contentsignals.org](https://contentsignals.org)) to the
  `User-agent: *` group: `search` is always `yes`, `ai-input` follows `aiSearch` and `aiUserFetch`, and `ai-train`
  follows `aiTraining`.
- robots.txt is a request, not a lock. Nothing is added to `Disallow` automatically: a list of private paths in a
  public file only advertises them. Protected pages are kept out of indexes by the header below, and by needing
  sign-in.

## X-Robots-Tag

```csharp
b.MapPage("/search", SearchAsync).AllowAnonymous().WithRobots("noindex, follow");
b.MapPage("/gallery", GalleryAsync).AllowAnonymous().WithRobots("noai, noimageai");
```

Routes that need sign-in (or groups, permissions, policies) and everything under `/_weblogic` always get
`X-Robots-Tag: noindex, nofollow`, whatever the handler set. On other routes a header the handler set itself wins
over `WithRobots`.

## llms.txt and Markdown pages

```csharp
web.AddSitemap()
   .AddLlmsTxt(o =>
   {
       o.Summary = "Recipes and cooking guides from Example Kitchen.";
       o.Details = "All recipes are tested. Prices are in EUR.";
       o.Sections["Optional"] = [new WebSitemapEntry { Path = "https://api.example.com/docs", Title = "API" }];
   });

b.MapPage("/recipes/{slug}", RecipeAsync).AllowAnonymous().WithMarkdown();
```

- `/llms.txt` ([llmstxt.org](https://llmstxt.org)) has the title (`siteName`), the summary, the details, the
  sitemap's pages (at most `MaxPages`, 1000, whatever the sitemap's file size) and your sections. Pages list their
  `Title` and `Description` when the sitemap provider sets them.
  Absolute links come from `publicBaseUrl`. Titles and descriptions are Markdown-escaped, so page content cannot
  add links, images or HTML.
- `WithMarkdown()` serves the page at `{path}.md` (`/` at `/index.md`): the request runs the page with all of its
  security, and the HTML of its `<main>` (or body) is converted. Navigation, header, footer, forms, scripts, hidden
  elements and anything marked `data-llm-skip` are left out. Page text is Markdown-escaped (`\[`, `\<`, `\*`… and
  list markers at a line start), and code keeps its text in a fence it cannot close, so text such as
  `[x](javascript:…)` or `<img onerror>` stays text. The page links to it
  (`Link: </recipes/soup.md>; rel="alternate"; type="text/markdown"`), and the Markdown links back with
  `rel="canonical"`. Pages listed in llms.txt link to their `.md` version.
- `bots.markdownForAcceptHeader` also answers `Accept: text/markdown` (preferred over `text/html`) on the page URL
  itself, with `Vary: Accept`.
- A page that needs sign-in still needs it at `.md`. Do not turn on `WithMarkdown()` for pages whose HTML holds
  something only a browser should get.

## Verified crawlers

With `bots.verify` (on), a request whose User-Agent names a crawler in the catalog is checked:

1. **Published IP ranges** (Googlebot, Bingbot, Applebot, OpenAI and Perplexity crawlers). The ranges are downloaded
   in the background the first time that crawler visits, then every `bots.rangeRefreshHours` (24). The download
   goes to the fixed URLs of the catalog through the `weblogic-bots` HTTP client (10 s, at most 2 MB); a failed
   download is retried after 15 minutes.
2. **Forward-confirmed reverse DNS** for crawlers with known domains (Googlebot, Bingbot, Applebot, Yandex, Baidu,
   Amazonbot), and while the ranges are not loaded yet: the PTR name must end in the crawler's domain and resolve back
   to the same address. One lookup per address at a time, at most `bots.maxConcurrentDnsChecks` (8) at once,
   `bots.dnsTimeoutMilliseconds` (1500) each; results are cached for 6 hours (undecided ones for 5 minutes).
3. Crawlers without either (ClaudeBot, CCBot…) stay **unknown**: they are treated as ordinary visitors.

The result is `request.Security.Bot` (`WebBotIdentity`: the catalog entry and `Verified`, `Fake` or `Unknown`).

- **Fake crawlers** (a crawler User-Agent from an address that is provably not its operator's) get 403 when
  `bots.refuseFakeCrawlers` is on (default). Requests from private addresses (loopback, 10/8, 172.16/12,
  192.168/16, CGNAT, link-local, IPv6 unique-local) are never refused: behind a proxy that is not set up in
  `forwardedHeaders`, every visitor has the proxy's address.
- **Rate limits**: a verified crawler uses one bucket per crawler, `bots.verifiedPermitsPerMinute` (600; 0 = the
  per-IP limit), instead of the site-wide per-IP limit, so crawlers that use many addresses are limited as one.
  Route policies can partition by crawler too: `"partition": "Bot"` (unverified requests fall back to the IP).
- **Signed requests** (HTTP Message Signatures, RFC 9421 "Web Bot Auth"): register an
  `IWebBotSignatureVerifier` with `web.AddBotSignatureVerifier<T>()`. A request whose `Signature` it accepts counts
  as that crawler, verified, from any address.
- Verification state lives in each node's memory; every node checks for itself.

## Settings

| Setting | Default | |
|---|---|---|
| `bots.aiTraining`, `bots.aiSearch`, `bots.aiUserFetch` | `allow` | `allow` or `disallow` in robots.txt |
| `bots.contentSignals` | false | `Content-Signal` line in robots.txt |
| `bots.verify` | true | check crawler User-Agents |
| `bots.refuseFakeCrawlers` | true | 403 for fake crawlers from public addresses |
| `bots.verifiedPermitsPerMinute` | 600 | bucket per verified crawler; 0 = per-IP limit |
| `bots.catalogPath` | (built in) | your own bot catalog |
| `bots.rangeRefreshHours` | 24 | IP range refresh |
| `bots.dnsTimeoutMilliseconds`, `bots.maxConcurrentDnsChecks` | 1500, 8 | reverse DNS limits |
| `bots.markdownForAcceptHeader` | false | Markdown for `Accept: text/markdown` |
