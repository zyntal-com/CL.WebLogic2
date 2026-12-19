# MiniBlog

A blog built on CL.WebLogic and CL.Data, running on MySQL. Run it with Docker as described in [`../docker`](../docker/README.md), or locally against the compose MySQL:

```bash
docker compose -f samples/docker/compose.yaml up -d mysql
dotnet run --project samples/MiniBlog     # http://localhost:5081
```

| Project | Contents |
|---|---|
| `MiniBlog` | The host. `BlogPages` serves home, tags, post and RSS from the output cache, tagged `posts`. `BlogSitemapProvider` lists the posts in the sitemap (an index beyond `MINIBLOG_SITEMAP_MAX_ENTRIES`) and llms.txt. CMS pages live under `/pages` (`CodeLogic.WebLogic.Cms`, stored in MySQL) and the blog is an OpenID Connect provider (`CodeLogic.WebLogic.Identity`, demo client `demo-app` when `MINIBLOG_OIDC_CLIENT_SECRET` is set). `AccountPages` handles sign-in, sign-out and password reset. `BlogSeeder` syncs the schema and seeds the editor account and demo posts once. `PluginInstaller` copies the shipped plugins into the writable data volume. |
| `MiniBlog.Data` | CL.Data entities, `BlogPostService` and `DocumentStore`. Shared by the host and the plugin. The WebLogic stores (users with lockout, sessions, recovery codes, widget settings, dashboards) come from `CodeLogic.WebLogic.Data` (`web.UseDataStores()`). Only the host references the MySQL provider (`CodeLogic.Data.MySql`). |
| `Plugins/MiniBlog.Admin.Plugin` | The admin area as a CodeLogic plugin. It contributes its own templates (embedded from `theme/`, `b.MapTemplates(...)`), `/admin` routes (admin group only), the `post-editor` form (`b.MapForm<T>()`) and an editors-only sidebar widget. All of these go away if the plugin unloads. Every write evicts the `posts` cache tag. |

Post bodies are Markdown. HTML typed into a post is shown as text, and links only allow safe schemes.

The host theme can override any plugin template by putting a file at the same path, for example `theme/admin/index.html`.
