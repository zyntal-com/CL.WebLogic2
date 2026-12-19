# CodeLogic.WebLogic.Cms

Content management for WebLogic sites: entries with revisions, drafts and publishing, rendered by the site's theme.

```csharp
web.AddCms(cms => cms
    .AddType(new WebCmsType { Name = "page", Template = "cms/page" })
    .AddType(new WebCmsType { Name = "post", PathPrefix = "/blog", Template = "cms/post", ListTemplate = "cms/blog" }));
```

- Revisions, optimistic concurrency, sanitized HTML bodies.
- Slug changes leave permanent redirects; the history is flattened (A→B→C becomes A→C).
- Preview links bound to the entry, revision, tenant and expiry (`no-store`, `noindex`, `no-referrer`).
- Publishing evicts cache tags (and CDN purges), updates the sitemap and llms.txt, batches IndexNow and sends signed
  webhooks.
- A JSON delivery and management API that accepts the identity provider's tokens.

Stores are in memory by default; `CodeLogic.WebLogic.Cms.Data` keeps them in MySQL, PostgreSQL, SQL Server or SQLite.
