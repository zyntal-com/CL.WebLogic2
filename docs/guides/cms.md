# CMS (add-on)

`CodeLogic.WebLogic.Cms` turns a WebLogic site into a content-managed site: entries with revisions, drafts and
publishing, rendered by the site's own theme, with private preview links, permanent redirects when a slug changes and a
JSON API for editors and headless clients. `CodeLogic.WebLogic.Cms.Data` keeps the content in a database.

```csharp
web.AddCms(cms => cms
    .AddType(new WebCmsType { Name = "page", Template = "templates/cms/page" })
    .AddType(new WebCmsType { Name = "post", PathPrefix = "/blog", Template = "templates/cms/post", ListTemplate = "templates/cms/blog" })
    .AddWebhook("https://build.example.com/hooks/cms", secret, "published", "unpublished", "slug-changed", "deleted"));

web.AddSitemap();                  // published entries are listed in the sitemap and llms.txt
web.UseCmsDataStore("Default");    // CodeLogic.WebLogic.Cms.Data; without it content is kept in memory
```

## Content types

| Setting | Default | Meaning |
|---|---|---|
| `Name` | (required) | Lowercase letters, digits and dashes |
| `PathPrefix` | `""` | Entries are served at `{PathPrefix}/{slug}`. An empty prefix serves `/{slug}`; routes with literal paths still win |
| `Template` | (required) | The theme template for one entry |
| `ListTemplate` | none | The theme template for the listing at `PathPrefix` (`?page=2`…) |
| `PageSize` | 20 | Entries per listing page |
| `InSitemap` | true | List published entries in the sitemap and submit them to IndexNow |
| `Markdown` | true | Serve a Markdown copy at `{path}.md` ([Bots and AI crawlers](bots.md)) |
| `OutputCachePolicy` | none | An output cache policy (`web.AddOutputCachePolicy`) for entry and listing pages; publishing evicts them at once. Ignored with an `IWebCmsEntryAccess` that is not `SameForEveryAnonymousReader` |

An entry template gets `model:entry` (`id`, `type`, `slug`, `url`, `title`, `summary`, `body`, `fields`, `revision`,
`published_at`, `updated_at`) and `model:preview` (true on a preview link). `body` is HTML that was sanitized when it
was saved, so `{model:entry.body}` writes it as HTML. A listing template gets `model:entries`, `model:page`,
`model:previous` and `model:next`.

```html
{extends:templates/base}
{block:content}
  {if:model:preview}<div class="alert alert-warning">Preview of revision {model:entry.revision}</div>{/if}
  <h1>{model:entry.title}</h1>
  {model:entry.body}
{/block}
```

## Entries, revisions and publishing

- Every save adds a revision. The live page shows the *published* revision until another one is published.
- Every change names the version it was made from (`version` in the API). A save based on an older version is
  refused with 409, so two editors cannot overwrite each other.
- Bodies go through the site's HTML sanitizer (`IWebHtmlSanitizer`) when they are saved, not when they are shown.
- `MaxRevisions` (100) revisions are kept per entry; older ones are removed, except the published one.
- A slug is lowercase letters, digits and single dashes, up to 200 characters, unique per tenant and type. Without a
  slug, one is made from the title.

## Slug changes

Once an entry has been published, changing its slug leaves a permanent (301) redirect from the old one. The history is
flattened: after A → B → C, both A and B redirect straight to C, never through B. Changing back to an old slug makes it
live again and turns the others into redirects to it. A new entry may take an old slug; the redirect gives way.

## Preview links

`POST /api/cms/v1/entries/{id}/preview` (optionally `{ "revision": 3, "minutes": 60 }`) returns a link to
`/_cms/preview?token=…`. The token is encrypted with the site's data protection keys and names the tenant, entry,
revision and expiry (`PreviewLifetime`, 24 h; at most `MaxPreviewLifetime`, 7 days). Anyone with the link can read that
revision, so it is answered with `Cache-Control: no-store`, `X-Robots-Tag: noindex, nofollow` and
`Referrer-Policy: no-referrer`. A link does not work for another tenant, after it expires or once the entry is deleted.
`POST /api/cms/v1/entries/{id}/preview/revoke` (`{ "version": 4 }`) stops every link of the entry made so far, and
unpublishing an entry does too. A custom `IWebCmsStore` must keep `WebCmsEntry.PreviewsRevokedAt` for that.

## What publishing sets off

Publishing, unpublishing, a slug change and a deletion:

1. evict the cache tags `cms`, `cms:entry:{id}`, `cms:type:{type}` and `sitemap` (pages, fragments and, through
   `IWebCdnPurger`, the CDN); CMS pages and API responses carry those tags;
2. submit the changed public URLs to IndexNow when `AddSitemap(s => s.IndexNow…)` is on (batched);
3. publish `WebCmsEntryChangedEvent` on the event bus;
4. send webhooks through the shared outbound sender (https, public addresses only, retries).

A plain save only publishes the event (`saved`) and the webhooks that subscribe to `saved`.

### Webhooks

The body is JSON: `event` (`cms.entry.published`…), `tenant`, `id`, `type`, `slug`, `url`, `status`, `revision`,
`at`. Check the `WebLogic-Signature: t={unix time},v1={hex}` header: `v1` is HMAC-SHA256 with the webhook's secret over
`{t}.{body}`. Refuse old timestamps (more than 5 minutes) to stop replays.

## API

Under `ApiPath` (`/api/cms/v1`; `null` turns the API off).

| Call | Who | |
|---|---|---|
| `GET /content/{type}?skip=&take=` | anyone (`DeliveryScope` for tokens, when set) | Published entries |
| `GET /content/{type}/{slug}` | anyone | One published entry; `404` with `redirect` for an old slug |
| `GET /entries?type=&status=` | `cms.edit` | Every entry |
| `POST /entries` | `cms.edit` | `{ type, slug?, title, summary?, body, fields? }` → 201 |
| `GET /entries/{id}` | `cms.edit` | The entry and its newest draft |
| `PUT /entries/{id}` | `cms.edit` | `{ title, summary?, body, fields?, version }`: a new revision |
| `GET /entries/{id}/revisions` | `cms.edit` | Revisions, newest first |
| `POST /entries/{id}/preview` | `cms.edit` | A preview link |
| `POST /entries/{id}/preview/revoke` | `cms.edit` | Stop the entry's preview links |
| `POST /entries/{id}/publish` | `cms.publish` | `{ version, revision? }` |
| `POST /entries/{id}/unpublish` | `cms.publish` | `{ version }` |
| `POST /entries/{id}/slug` | `cms.publish` | `{ slug, version }` |
| `DELETE /entries/{id}` | `cms.publish` | Deletes the entry, its revisions and redirects |

The permission names are `EditPermission` and `PublishPermission`. Browser calls need the CSRF header like any other
unsafe request. Bearer tokens (from the [identity provider](identity-provider.md) or `AddJwtBearer`) and API keys also
need the `cms:write` scope (`ManagementScope`) for management calls, so a credential issued for something else cannot
change content. `DeliveryScope`, when set, is required of them for the delivery calls.

## Who can read an entry

By default every published entry is public. Register an `IWebCmsEntryAccess` to keep some entries for signed-in
readers or staff, for example from a field of the published content:

```csharp
web.AddCms(...).UseCmsEntryAccess<ArticleAccess>();

public sealed class ArticleAccess : IWebCmsEntryAccess
{
    public ValueTask<bool> CanReadAsync(WebCmsEntry entry, HttpContext? httpContext, CancellationToken ct) =>
        ValueTask.FromResult(entry.Published!.Fields.GetValueOrDefault("visibility")?.ToString() != "internal"
                             || httpContext?.User.Identity?.IsAuthenticated == true);

    // Only the identity decides, and signed-in readers never use the output cache: anonymous pages can be shared.
    public bool SameForEveryAnonymousReader => true;
}
```

The policy applies to entry pages (and their Markdown copies), listing pages, the delivery API, the sitemap and
`llms.txt`. For the sitemap `httpContext` is `null`: answer for an anonymous visitor. A listing page or API page is
filtered after it is read, so it can hold fewer entries than `PageSize`/`take`. Preview links and the management API
are not affected.

With your own access rule, the types' `OutputCachePolicy` is ignored unless the rule sets
`SameForEveryAnonymousReader` to `true`: a page cached for one anonymous visitor is served to every other, so a rule
that looks at anything in the request besides the signed-in user (the client address, a header, a cookie of your own)
must leave it `false`.

## Stores

`IWebCmsStore` keeps entries, revisions and redirects. The default is in memory (one node, lost on restart); the cluster
readiness check refuses it on a cluster. `UseCmsDataStore(connection)` uses CodeLogic.Data (`wl_cms_entries`,
`wl_cms_revisions`, `wl_cms_redirects`, created at startup): the slug is claimed by a unique index and updates are
conditional on the version, so the rules hold across nodes. `WebLogicCmsDataBuilderExtensions.Tables()` lists the
tables for migration scripts.

## Tenants

Every entry belongs to the tenant of the request that created it (`""` without tenants). Pages, listings, previews,
the API and the sitemap only see the current tenant's content. The CMS tables (`wl_cms_entries`, `wl_cms_redirects`)
hold tenant ids up to 128 characters, like the other `wl_*` tables; the `production` schema sync widens an existing
`tenant_id` column from 64 at startup.
