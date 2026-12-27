# CL.WebLogic2

`CodeLogic.WebLogic` — the web application toolkit for [CodeLogic](https://github.com/zyntal-com/CodeLogic) 5.0,
rebuilt from the ground up.

📖 **Documentation: <https://zyntal-com.github.io/CL.WebLogic2/>** · 📝 [Release notes](https://zyntal-com.github.io/CL.WebLogic2/release-notes.html)

WebLogic gives a CodeLogic application the runtime pieces of a web stack — routing on real
ASP.NET Core endpoints, an ordered security pipeline, auth flow helpers (passwords, passkeys,
TOTP, magic links, API keys, external providers), templates, forms, widgets and realtime — while
the application keeps ownership of persistence and policy.

> **Status:** 5.2.x, on CodeLogic 5.0 and .NET 11. A stable package has a plain version number, a preview ends in
> `-preview`; while nuget.org has no stable 5.2 (the newest stable is then 5.1), add `--prerelease` to get it. See the
> [release notes](https://zyntal-com.github.io/CL.WebLogic2/release-notes.html) and `CHANGELOG.md` for what is in
> each release, [Upgrading to UI kits](docs/guides/upgrading-ui-kits.md) when coming from 5.1, [Upgrading to 5.1](docs/guides/upgrading-to-5.1.md) when coming from 5.0 and
> [Upgrading to 5.0](docs/guides/upgrading-to-5.md) when coming from 4.9. The previous `CL.WebLogic` 0.x line is
> not compatible.

## Principles

- **A toolkit, not a product.** Contracts and helpers live here; your app (or a sample) decides
  how users, sessions, dashboards and content are stored.
- **Secure by default.** Routes require authentication unless they opt out, CSRF is enforced on
  every unsafe request, responses are hardened, and dev-only in-memory stores refuse to run in
  production.
- **No third-party dependencies beyond CodeLogic.\*.** Security code is written in-house on the
  .NET cryptography primitives; the JS client has zero npm dependencies.
- **CodeLogic style.** Small single-purpose files, folder-per-namespace, lifecycle-managed
  library with live config reload (`IConfigReloadable`).

## Documentation

The `docs/` folder is a DocFX site, published to GitHub Pages by `docs.yml` at
<https://zyntal-com.github.io/CL.WebLogic2/>:

- [Getting started](docs/getting-started.md)
- [WebLogic.UIKit](docs/guides/web-ui-kit.md): our own web UI kit, and how to add it to a site.
- [Guides](docs/guides/index.md): configuration, routing, the security pipeline, authentication,
  forms, templates, the JS client, widgets and dashboards, realtime, caching, plugins, testing,
  deployment, the database add-on, the security model, performance and upgrading to 5.0.
- [Scenarios](docs/scenarios/index.md): marketing site, CMS, admin back office, multi-tenant SaaS,
  SPA/mobile API, intranet behind a proxy, gaming community, plugin platform, cluster.
- [Release notes](docs/release-notes.md): every release since 5.0, with what is new, fixed and changed.

Build it locally with `dotnet tool install -g docfx` and `docfx docs/docfx.json --serve`.

## Repository layout

| Path | Contents |
| --- | --- |
| `src/CL.WebLogic` | The toolkit (`CodeLogic.WebLogic`) |
| `src/CL.WebLogic.Testing` | Test host and fakes (`CodeLogic.WebLogic.Testing`) |
| `src/CL.WebLogic.Data` | Optional database stores and key ring on CL.Data: MySQL, PostgreSQL, SQL Server or SQLite (`CodeLogic.WebLogic.Data`) |
| `src/CL.WebLogic.ExternalLogins` | Optional Steam and OAuth 2.0 / OpenID Connect sign-in (`CodeLogic.WebLogic.ExternalLogins`) |
| `src/CL.WebLogic.Identity` | Optional OpenID Connect provider: other apps sign in with the site's accounts (`CodeLogic.WebLogic.Identity`) |
| `src/CL.WebLogic.Cms` | Optional CMS: entries, revisions, publishing, previews, slug redirects and a content API (`CodeLogic.WebLogic.Cms`) |
| `src/CL.WebLogic.Cms.Data` | Database store for the CMS on CodeLogic.Data (`CodeLogic.WebLogic.Cms.Data`) |
| `tests/` | Unit and integration tests |
| `samples/` | StarterWebsite (JSON-file persistence), MiniBlog (MySQL, admin plugin) and Showcase ([WebLogic.UIKit](https://zyntal-com.github.io/WebLogic.UIKit/): 16 themes, forms, tables, dialogs) |
| `samples/docker` | The deployable demo: `docker compose up -d --build` (see its README) |
| `tools/` | Client bundler (build-time) and `CL.WebLogic.LoadTest` |
| `docs/` | DocFX documentation site |

## Building

```bash
dotnet build CL.WebLogic2.slnx -c Release
dotnet test CL.WebLogic2.slnx -c Release
```

Requires the .NET 11 SDK (pinned in `global.json`). All dependencies restore from nuget.org — no
sibling repositories are needed.

## Versioning

`major.minor` comes from `version.txt` and is set by hand (`5.2`); its major follows the CodeLogic line. The patch is the
CI run number. `release` publishes `5.2.<run>`, `prerelease` publishes `5.2.<run>-preview`.

Pushing to `main` never publishes. Releasing is always a deliberate push of `main` to a release branch:

```bash
git push origin main:prerelease   # 5.2.<run>-preview
git push origin main:release      # 5.2.<run> (stable)
```

## License

MIT © Zyntal.com
