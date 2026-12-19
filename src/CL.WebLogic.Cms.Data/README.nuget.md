# CodeLogic.WebLogic.Cms.Data

Keeps the content of `CodeLogic.WebLogic.Cms` in MySQL, PostgreSQL, SQL Server or SQLite through CodeLogic.Data.

```csharp
web.AddCms(cms => cms.AddType(new WebCmsType { Name = "page", Template = "cms/page" }));
web.UseCmsDataStore("Default");
```

Tables `wl_cms_entries`, `wl_cms_revisions` and `wl_cms_redirects` are created at startup. A slug is claimed by a
unique index, and every update names the version it replaces, so two editors on two nodes cannot overwrite each other.
