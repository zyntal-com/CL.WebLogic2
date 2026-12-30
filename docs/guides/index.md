# Guides

One page per area. Each one starts with what the toolkit does for you and ends with what your
application has to supply.

| Guide | Covers |
|---|---|
| [Configuration](configuration.md) | The `config.weblogic.json` sections, live reload, restart-only settings |
| [Routing and results](routing.md) | Contributors, route groups, handlers, results, minimal APIs alongside |
| [Security pipeline](security-pipeline.md) | Stages, authorization policies, CSRF, headers, proxies, rate limits, audit |
| [Authentication and accounts](authentication.md) | Stores, sign-in, two-factor, recovery codes, links, API keys, external providers, tenants |
| [Passkeys](passkeys.md) | Passwordless sign-in, passkey as second factor and step-up, the client buttons, what is verified, testing |
| [External logins (add-on)](external-logins.md) | Steam and OAuth 2.0 / OpenID Connect providers with presets |
| [Connected apps](connected-apps.md) | The apps and external logins of an account, and taking them back |
| [Database stores (add-on)](data-stores.md) | Every store and the key ring on CL.Data: MySQL, PostgreSQL, SQL Server or SQLite |
| [Forms](forms.md) | Form models, rendering, validation, options, uploads, wizards, anti-bot |
| [UI kits](ui-kits.md) | Markup for your CSS framework: kit files, handlers, kits from plugins |
| [WebLogic.UIKit](web-ui-kit.md) | Our own web UI kit: how to add it to a site |
| [Server side of the kit's controls](kit-controls.md) | Loose uploads, signatures, drag order, messages pushed over realtime |
| [Templates and themes](templates.md) | Syntax, encoding contexts, filters, layouts, Markdown, theme sources |
| [Localization](localization.md) | Request cultures, texts per culture and their fallback, the culture switch, caching per culture |
| [JavaScript client](client.md) | Modules, http, forms, navigation, commands, controls that save at once |
| [Widgets and dashboards](widgets-dashboards.md) | Widgets, areas, placements, settings, per-owner dashboards |
| [Realtime](realtime.md) | SSE and WebSocket, audiences, tenants, backplanes, event bridges |
| [Caching](caching.md) | Output cache rules, tags, fragment cache |
| [Plugins](plugins.md) | CodeLogic plugins contributing routes, forms, widgets and templates |
| [Testing](testing.md) | `CodeLogic.WebLogic.Testing`, the browser test page |
| [Deployment](deployment.md) | Production checklist, proxies, Docker, DataProtection |
| [Maintenance mode](maintenance.md) | 503 with the error page for everyone but health checks and chosen admins, without a restart |
| [Security model](security-model.md) | What is protected, by what, and the documented limits |
| [Performance](performance.md) | Measured numbers, what is cached, the load tool |
| [Upgrading to UI kits (5.2)](upgrading-ui-kits.md) | From 5.1: framework markup moves from the library to a kit file |
| [Upgrading to 5.0](upgrading-to-5.md) | From WebLogic 4.9: .NET 11, CodeLogic 5, the database add-on, existing MySQL tables |
| [Migrating from 0.x](migrating.md) | Concept map from the old CL.WebLogic |
