# Changelog

## 5.2.39-preview (2026-12-30)

### Added

- **Server side of the kit's controls** (guide: Server side of the kit's controls):
  - `request.CheckUploadsAsync` checks files that are not part of a form, with the rules of a form's file field; one
    refused file refuses all. New error codes `WebUploadErrorCodes` and the text `forms.fileMissing`.
  - `WebSignatureReader` validates what the signature field posts (`WebSignatureRules`, `WebSignatureErrorCodes`);
    `WebSignature.ToSvg()` makes the picture on the server. The PNG the browser sends is checked for format and size
    only.
  - `WebDrop` and `WebDragOrder` work out the new order after a drag. Ids are compared ordinally (character for
    character), also when the set of movable ids was made with another comparer. A foreign id, an item the user may not
    move and a changed list all give the same conflict, `weblogic.drag.changed`.
  - `request.ReadMessageAsync` reads a message and `request.PushMessageAsync` pushes it over realtime to at most 100
    participants, only when the signed-in sender is one of them.
- **Maintenance mode** (`maintenance` config, `WebMaintenanceMode`, `IWebMaintenanceStore`,
  `web.UseMaintenanceStore<T>()`), off by default and switched without a restart. It answers `503` with `Retry-After`,
  `Cache-Control: no-store` and the themed error page (problem JSON to API callers). Probe paths, theme and client files,
  `/_weblogic/csrf`, `security.loginPath` with everything below it, `maintenance.allowPaths` and signed-in users in
  `allowGroups` or with one of `allowPermissions` get through.
  - `maintenance.enabled` in the config cannot be turned off from code.
  - The switch set in code is kept in memory by default: a restart turns it off and each node has its own. With
    `cluster.enabled` it logs a warning when first used.
  - When the store fails, the error is logged once per outage and the state it last gave stays in force on that node
    (off when it never answered); the config setting applies as usual.
  - Realtime connections that are already open stay open.
- **Connected apps:**
  - `WebOidcConnectedApps` (identity provider add-on) lists the apps a user let in and disconnects them: the approval is
    forgotten and every authorization revoked. This does not change the user's security stamp. JWT access tokens that an
    API checks on its own work until they expire, and a client with `RequireConsent = false` can be authorized again
    without a question.
  - `WebExternalLogins` lists and unlinks external logins and refuses to remove the last way to sign in
    (`weblogic.auth.last_sign_in_method`, unless `allowLast`). Unlinking through it changes the security stamp, so the
    user's sessions end; keep the current one with `request.Auth.RefreshAsync`. `WebExternalLoginFlow.UnlinkAsync` is
    unchanged and leaves the stamp alone.
  - New `IWebUserExternalLoginStore.ListExternalLoginsAsync`, implemented by the in-memory and database stores. It has a
    default that throws `NotSupportedException`: a store of your own still compiles, and must implement it to use
    `WebExternalLogins`.
- Showcase: WebLogic.UIKit 0.3.3; passkey, external, two-factor and recovery code sign-in; a Connected apps page, where
  adding a provider is a `POST` after a recent sign-in; a Desk page for the kit's controls; a maintenance switch. The
  made-up accounts and the practice provider exist in Development only.
- Guides for the above. The identity guides say what is tested, that the OpenID conformance suite has not been run,
  and the known gaps.

### Changed

- **Check when upgrading:** there is a new built-in security stage, `maintenance` (order 675, just before
  `authorization`). A stage of your own with that name now stops startup: rename it.

## 5.2.38-preview (2026-12-29)

### Added

- Client event `auth:reauthenticate` for every request refused because the sign-in is too old, and the opt-in
  `client.redirectOnReauthentication`, which goes to the login page and back. These `401` answers now carry
  `X-WebLogic-Reauthenticate`.
- `data-wl-filter` on a GET form navigates on submit and on select change, leaving empty fields out and keeping focus.
- The templates guide covers partial arguments, loop items in partials, closing tags and common mistakes.
- **Booking times:** `web.AddBookings()` lets a visitor, signed in or not, hold a time for a short while and book it;
  clashes are refused, with limits per visitor, per user or address and for the whole store. Kept in memory by default,
  or in your own `IWebBookingStore`. The Showcase uses it.
- **Server-side data grids:** `WebGridRules` and `WebGridRequest` read page, size, sort, group, search and column
  filters against an allow-list, with limits on size and text length. `WebGridColumns<T>` applies them to a LINQ query
  or a list without building query text. See the new guide, Server-side data grids.
- `security.audit.recordAllRequests` records one `request` entry per request (method, path without query, status, user,
  tenant, hashed IP, trace id). Off by default, and limited to half of the audit queue. Before, the setting did nothing.
- Themed error pages get `wait`, the Retry-After seconds, as `{model:wait}`.

### Changed

- **Check when upgrading (templates):** a bare name equal to an active loop alias now means the loop item in partial
  arguments, conditions, `{switch:}`/`{foreach:}` sources and `{raw:…}`. Before, it read the model or global value of
  that name; write `model:name` for that. Check `{raw:alias}` in particular: it now writes the item unescaped.
- **Check when upgrading (templates):** some mistakes that were printed or silently ignored are now errors: else-if
  spellings, spaced or unknown closing tags, a `{layout:}` that is not first, a second `{else}`, unfinished block tags,
  and filters or operators such as `==` in conditions. Run the theme checker.
- The compiled template format is 3. Update the template compiler tool and rebuild; older compiled templates are
  ignored with a warning and compiled at run time.
- **Check when upgrading (proxy):** `Cross-Origin-Opener-Policy` is sent only over HTTPS or to this machine. Behind a
  proxy that ends TLS, configure forwarded headers or an https `publicBaseUrl`, or the header is no longer sent.
- The in-memory widget and dashboard stores warn on their first save outside Development instead of at every start,
  and `ClusterReadinessCheck` no longer lists them.
- `WebLogic.bus.emit` returns false when a handler called `preventDefault()`; `WebLogic.navigate` accepts `focus`.
- The Add, Remove, Next, Back, Submit and "Choose…" texts of rendered forms come from the text localizer (`forms.*`),
  and the client's failure messages can be localized with `client.*` texts.
- `.vtt` is in the default `theme.allowedAssetExtensions`. A saved configuration keeps its own list: add it there.
- A Color form field is checked on the server and accepts only `#rrggbb`.
- **Behaviour:** `WebThemeChecker.Check` and the theme check tool report missing `{layout:}` and `{partial:}` targets.
  A theme that uses a plugin's templates reports errors until you pass the plugin's template folders.

### Fixed

- Templates: a bare loop alias (`room=r`, `{if:r}`) and a bare `item` no longer give nothing silently.
- Templates: closing-tag errors name the opening tag, its line and the expected closer.
- A GET form with `data-wl-form` that is answered with a page now navigates to it.
- A `RegularExpression` is converted for the HTML `pattern` attribute, so browsers no longer reject it.
- Instant-save controls of one setting share a queue, so their requests cannot overtake each other. Buttons are each
  sent in click order.
- Page modules (`data-wl-module`) are mounted in repeater rows added in the browser.

## 5.2.37-preview (2026-12-29)

Changes since the 5.2.36 preview. The sample site `samples/Showcase` now carries WebLogic.UIKit 0.3.1.

### Changed

- Theme assets up to **2 MB** (before: 256 KB) are kept in memory and sent precompressed with Brotli or gzip, also with
  `compression.enabled` off. A UI kit's one stylesheet and one script were above the old limit and went out
  uncompressed: for WebLogic.UIKit about 1.8 MB, now about 0.4 MB. `ThemeAssetResolver.MaxCachedFileBytes` is the new
  value.

### Fixed

- The stylesheets of the UI kit get a `Link: rel=preload` header, as `{asset:...}` stylesheets do.
- The theme preview no longer offers a folder with no pages and no parent, such as the theme a UI kit ships its files
  in. Previewing it broke every page of the administrator's session.
- A theme sync also drops the file content kept in memory, not only the resolved paths.

### Dependencies

- CodeLogic data library 5.0.146 → 5.0.149.

## 5.2.36-preview (2026-12-27)

Changes since the 5.2.35 preview. The sample site `samples/Showcase` now carries WebLogic.UIKit 0.3.0. Coming from 5.1,
read `docs/guides/upgrading-ui-kits.md` first.

### Changed

- **An upload in parts starts only with the grant of a rendered form** (breaking for clients of 5.2.35-preview that build
  the address themselves). `data-wl-upload` now ends in `?grant=...`, and `POST /_weblogic/forms/{form}/upload/{field}`
  answers 403 without a valid one. So a field on a page for signed-in users or administrators no longer takes anonymous
  uploads; public forms work as before, and WebLogic.UIKit needs no change. A client that does not render the form gets
  the address from `request.Forms.UploadAddress<TForm>(field)`. A page left open longer than
  `forms.partUploadLifetimeMinutes` (720) has to be reloaded before it can upload.
- `forms.partUploadMaxWaitingBytes` counts the bytes that are waiting, no longer the announced size of every started
  upload. A part is refused with 503 while there is no room, and can be sent again. The limits per visitor still count the
  full size.

### Fixed

- Setup guides: `docs/getting-started.md` publishes the theme's pages and styles; it and `docs/guides/web-ui-kit.md` say
  which `codelogic` folder the application reads and copy the settings file from the project there;
  `web-ui-kit.md` says how to install a version that has UI kits.

### Security

- Starting uploads without sending anything could use up the room for uploads in parts and block everybody else's.

### Correction

- The 5.2.35-preview notes said that upload tickets are bound to the visitor. They are bound to the form and field, and to
  the user and tenant when somebody is signed in. Visitors who are not signed in are not told apart: whoever holds such a
  ticket can use it.

## 5.2.35-preview (2026-12-26)

### Added

- **Uploads in parts**: `[WebFile(InParts = true)]` (`WebFileRules.InParts`) lets a client send large files in parts before the
  form: `/_weblogic/forms/{form}/upload/{field}` and `/_weblogic/forms/upload-parts`. Tickets are DataProtection-protected and
  bound to form and field, and to user and tenant when signed in (visitors who are not signed in are not told apart;
  corrected in 5.2.36-preview); parts are kept on disk, so no server state is needed. The upload checks are the same
  as for posted files, and also run on the name and size and on the first part. A form takes an upload for itself before the
  checks, so it cannot be exchanged afterwards or used by two forms, and gives it back when the form is refused. New settings:
  `forms.uploadPartBytes`, `partUploadFolder`, `partUploadLifetimeMinutes`, `partUploadIdleMinutes`,
  `partUploadMaxWaitingBytes`, `partUploadMaxWaitingBytesPerVisitor`, `partUploadMaxWaitingPerVisitor` (50 uploads), all
  range-checked at startup and on reload; a raised part size waits for the restart. A reservation for which no part has come
  or is on its way is dropped after 5 minutes. New message `forms.fileGone`. What is over is deleted at
  startup, every few minutes and when an upload starts; only a new part keeps an unfinished upload alive. The default folder
  is the application's own and, on Unix, readable by its account only.
- Cluster mode checks uploads in parts: a form with an `InParts` field needs `forms.partUploadFolder` (or `WebPartUploads` in
  `Cluster.AllowNodeLocal`), and warns about an empty `security.audit.ipHashKey`.
- Sample `samples/Showcase`: a site in WebLogic.UIKit with orders, a smart home, charts, menus and a welcome guide.
- Guide `docs/guides/web-ui-kit.md`: adding WebLogic.UIKit to a site.

## 5.2.33-preview (2026-12-26)

CSS framework support moves out of the library into UI kit files. See `docs/guides/upgrading-ui-kits.md`.

### Added

- **UI kits** (`UiKits/`): a declarative JSON format (`schemaVersion` 1, schema in the package as
  `schemas/uikit.schema.json`) for form parts per field type, element order, wizard step states, input groups, toasts,
  overlays, the confirm dialog, suggestions, progress, save states, widget and dashboard wrappers, variants and assets.
  Optional elements cover what frameworks draw their own way: around an input (`wrap`), after a checkbox (`checkMark`),
  around its text (`checkText`) or its label and help (`content`), separate `prefix` and `suffix`, and labels, help and
  errors before or after the control (in a list of choices: between legend and choices).
  `extends` with cycle and depth checks. Validation is by hand (no dependency), reports every problem with its path, and
  refuses markup, event handlers, styles, URLs and `data-wl-*`. `web.AddUiKit(file | assembly, resource | source)`,
  `b.MapUiKit(...)` for plugins (removed on unload; names are never taken over), `WebUiKitRegistry`.
- `IWebUiKitHandler` with `web.AddUiKitHandler<T>()` / `b.MapUiKitHandler(...)`: writes single form parts (`WebFormPart`);
  handlers of extended kits are asked next. In the browser `WebLogic.ui.use(handler, kit?)` and `ui.standard`.
- `WebLogicConfig.UiKit`, checked by `WebUiKitGuard` when the host starts (after the plugins). When the kit disappears
  later, `plain` is used and `WebLogicHealthCheck` is degraded.
- `{form:id kit="..."}` and `{ui_kit}` (the kit's stylesheets and scripts; also when the client is off).
- `data-wl-save`: instant-save controls with one request at a time, newest value wins, revert, CSRF, `keepalive`,
  `data-wl-save-state`, status text, announcements and events. `WebLogic.save(element)`.
- `WebLogic.ui.confirm(message, options)`: a modal `<dialog>` from the kit, answered "no" when partial navigation replaces
  the page (`ui.dismiss()`) or when it cannot be shown; `data-wl-confirm-title/-ok/-cancel/-variant`.
- `WebFieldType.Switch`, `Prefix` / `Suffix` on `[WebField]` and `WebFieldBuilder.Affix(...)`, a `class` in
  `WebFieldBuilder.Attribute` is merged with the kit's, and `http` requests take `keepalive`.
- 17 sample kits in `samples/ui-kits` (Bootstrap 4.6, 5.3 and 6.0.0-alpha.2, Tabler, Halfmoon, Bulma, Foundation, UIkit,
  Fomantic-UI, Materialize, Beer CSS, Spectre, Pico, Primer, GOV.UK, Tailwind CSS, daisyUI) with the stylesheets they were
  tested with; none of it is in the packages. Tests check that each class exists in the framework's stylesheet, that `src/`
  names no framework, and every kit in headless Chrome without console or CSP errors (three frameworks ask for web fonts
  that are not included; those messages are left out).

### Changed

- One form renderer (`WebFormRenderer`, sealed) and one client UI (`standard.js`), both driven by the kit. The markup of
  the `plain` and `bootstrap5` kits is byte-identical to 5.1.32 (`FormMarkupBaselineTests`).
- Errors added by the browser are placed where the server places them.
- The client starts at `DOMContentLoaded`, after deferred and module scripts.
- The StarterWebsite and MiniBlog samples use `uiKit` and drop the old keys from existing configuration files.

### Fixed

- Rules of an unticked checkbox or switch never ran, so `[Range(typeof(bool), "true", "true")]` (accept the terms) was not
  enforced. That range now makes the field required, on the server and in the browser, with its `ErrorMessage`
  (`WebFieldDefinition.RequiredMessage`); other validation attributes on the property run for `false` as well.
- Ajax wizard steps lost `class`, `submit`, `action` and the renderer of `{form:...}` after the first step. They travel in
  a protected hidden field (`__wl_wizard_options`).
- `setBusy` wrote `aria-busy=""` instead of `"true"`.
- A script in `WebLogicPending` that throws no longer stops the client from starting.
- A `class` or `role` can no longer be written twice on an input.
- A field hidden by its condition stays hidden when a field class sets `display`.

### Breaking

- `Forms.Renderer` and `Client.UiAdapter` are removed: startup fails while they are set, also when the app writes them from
  code. The message names the keys and the file, and its full path is logged. The default is `plain` for forms
  too (was `bootstrap5`).
- Removed: `IWebFormRenderer`, `AddFormRenderer<T>()`, `Bootstrap5FormRenderer`, `PlainFormRenderer`, `FormCssClasses`,
  `WebFormRenderOptions.Renderer`, `{form:... renderer="..."}`, `weblogic.bootstrap5*.js`, `ui.setAdapter` and `ui.adapter`.
- `WebFormRendererServices` takes a `WebUiKitRegistry`.
- `WebCompiledTemplateFormat.CurrentVersion` is 2 (for `{ui_kit}`): templates compiled by an older tool are compiled at run
  time instead and a warning is logged. Update `CodeLogic.WebLogic.TemplateCompiler` with the package.
- Forms with an unticked box that must be ticked, or that another validation attribute refuses, are now rejected.
- Constructors of `ThemeTemplateLoader`, `ClientScriptProvider` and `WebLogicHealthCheck` and `WebFormSchema.Build` have new
  optional parameters: recompile code that calls them. `WebFieldType` has the new member `Switch`.
- The plain toast and overlay of the variant `error` have the class `wl-toast--danger` / `wl-overlay--danger`.
- `data-wl-confirm` uses the kit's dialog, so `widgets.action()` waits for the answer.

## 5.1.32 (2026-12-21)

### Added

- `AccountClaimedEvent(string UserId)`: published when an account whose e-mail address was never confirmed is
  claimed through a magic link or password reset, right after its `SecurityStampChangedEvent`. Use it to tell the
  owner, audit the take-over or clean up app data the earlier registrant left.

## 5.1.31 (2026-12-21)

Stable release of 5.1.29-preview and 5.1.30-preview (both December 2026 security audits; see their
sections below, including Breaking).

### Changed

- CodeLogic.Storage 5.0.147 (from 5.0.139): additive only (public object URLs with signed, expiring tokens;
  `Cache-Control`/`Content-Disposition` on uploads; AWSSDK.S3 and Google.Cloud.Storage.V1 updates). Every other
  CodeLogic package (CodeLogic, Data with the MySQL/PostgreSQL/SQL Server/SQLite providers, Mail, the libraries) and
  test dependency was already current. No vulnerable packages, direct or transitive.

## 5.1.30-preview (2026-12-21)

Fixes from the final whole-code security audit (December 2026). Every fix comes with a regression test. A few
behaviour changes close real holes; they are listed under Breaking with what to do.

### Security

- **Accounts: taking back a squatted account removes the squatter.** Claiming an account whose e-mail address was
  never confirmed (magic link or password reset) now removes everything the earlier registrant set up — password,
  two-factor, recovery codes, passkeys, external logins and API keys — rotates the security stamp and ends every
  session. Passkey sign-in honours `auth.requireConfirmedEmail`.
- **Sessions: a revoked session can no longer come back.** A loaded session is written back with the new update-only
  `IWebSessionStore.UpdateAsync`; a session revoked while one of its requests was running is not recreated, and its
  cookie is expired. Only newly issued ids are inserted.
- **Sessions: `RefreshAsync` no longer adopts a security stamp changed elsewhere**; the session ends instead.
- **Identity provider: tokens only work on the tenant that issued them.** Grants record their tenant and issuer
  (`WebOidcGrant.TenantId`, `Issuer`); code exchange, refresh, access tokens, introspection, revocation and userinfo
  are refused on another tenant's host, for site-wide clients too. Back-channel logout tokens carry the grant's issuer.
- **Bearer tokens of another tenant are refused** by both `WebOidcBearerHandler` and `BearerTokenAuthenticationHandler`
  (`bearer-tenant`), as API keys already were.
- **Introspection is limited to the caller's own tokens** unless the client sets `MayIntrospectAnyToken`.
- **Userinfo re-validates the access token**, so a foreign JWT carrying `grant_id`/`client_id` claims releases nothing.
- **JWT bearer: unknown key ids can no longer cause a JWKS fetch storm**; concurrent refreshes share one fetch and an
  unreachable issuer gives 401 instead of 500.
- **Templates: `{partial}`, `{rendersection}` and `{section}` may only be used in element text.** Inside a script, an
  attribute or a comment a partial's values were encoded for the wrong context and could run script with a valid nonce.
- **Templates: `{if}`/`{switch}` branches are tracked separately.** A value written where branches leave the markup in
  different places is a parse error (`<a {if:x}href{else}title{/if}="{model:url}">` let `javascript:` through). Blocks
  and markup directives are refused inside comments.
- **Templates: the context tracker follows the HTML spec more closely**: comments end at `<!-->`, `<!--->` and `--!>`,
  bogus comments are modelled, `textarea`/`title` are RCDATA and `xmp`/`iframe`/`noembed`/`noframes`/`noscript`
  RAWTEXT. Values inside comments use a new `Comment` context that also encodes `-`.
- **Templates: a URL value after `/` or `\` cannot start another slash**, so `src="/{model:x}.js"` can no longer become
  `//evil.example/…`. `meta content` and SVG `set`/`animate` `to`/`from`/`values`/`by` are scheme-checked URLs.
- **Templates: new `|markdown_ugc` filter** for visitor Markdown (`rel="nofollow ugc noopener noreferrer"`, no images).
- **Forms: the default `action` and the success redirect use the URL-encoded path.** `/%5Chost` no longer becomes
  `/\host`, which posted the form and its CSRF token cross-site. Local redirects are always percent-encoded and never
  `//host`; non-ASCII paths no longer cause a 500.
- **Forms: provider-backed autocomplete values are checked with `IsValidAsync`**, and rendered forms apply the
  provider's `AllowAnonymous`/`Policy` before writing options into the page.
- **Forms: provider checks run once per distinct value**, at most 100 per field (`WebFormService.MaxProviderValuesPerField`).
- **Uploads: active markup is detected anywhere in the first 64 KB** and in UTF-16 with a byte order mark, for
  extensions without a signature (`.html`, `.svg`, …).
- **Outbound: the guarded clients (`weblogic-outbound`, `weblogic-bots`) never use a proxy**, so `HTTPS_PROXY` or the
  system proxy can no longer bypass the public-address check.
- **Output cache: an app's policy can no longer undo WebLogic's rules.** Personal responses are never stored and
  entries always vary by host, headers, tenant, culture and theme. Cache paths are case-sensitive.
- **CMS: a type's output-cache policy is ignored with a custom `IWebCmsEntryAccess`** unless the rule sets
  `SameForEveryAnonymousReader`.
- **Requests no endpoint matched** (`app.Run`, `Map` branches after WebLogic) now get the body limit, and the CSRF
  check when WebLogic cookies were sent.
- **Realtime:** bridged events can name a tenant (`tenant:` selector); tenant-less `Internal` messages only reach
  operators without a tenant; connections re-check groups and permissions every round, close on lockout and when their
  token expires (`WebIdentity.ExpiresAt`); identities keep their own tenant; tickets refuse an ended session.
- **Client:** `data-wl-form` no longer sends the CSRF field to another origin or puts it in a GET query string;
  `WebLogic.dom.el()` refuses `srcdoc`; same-origin checks resolve against `document.baseURI`, as `fetch` does.
- **SEO:** page text in `/{page}.md` and `/llms.txt` is Markdown-escaped and code gets a fence it cannot close, so page
  content can no longer add live links or raw HTML.
- **Themes: asset paths must match the file name's letter case on every platform**, so on Windows each casing no
  longer gets its own slow compression. On-demand compression uses Brotli quality 5 / GZip Optimal, and a full cache
  evicts entries instead of emptying.
- **Sitemaps: the entry count is cached per tenant** for `CacheSeconds`, and pages past the end return 404 without a
  catalog scan.
- **A pending second factor completes only on its own tenant**, and user stores no longer overwrite lockout state from
  a stale `UpdateAsync` copy.

### Fixed

- Wrong passwords no longer lock out accounts that have no password.
- Re-authentication and password change check the signed-in user by id, not by name; re-authenticating as another
  account reports `InvalidCredentials`.
- A passkey counts as the second factor after a required password change.
- Session values no longer carry over to a different user; a failing session store can no longer keep a signed-out
  browser signed in.
- IP-bound sessions survive restarts and node switches without `security.audit.ipHashKey`.
- JWT bearer identities keep `auth_time`, so `RequireRecentSignIn` works for them.
- Identity provider: `max_age=0` works, and a huge `max_age` is `invalid_request` instead of a 500.
- Forms: repeater items keep their posted indexes for validation, show-when, errors and files; a required file from an
  earlier wizard step no longer blocks completion; fixed choices store the option's own spelling; a repeater field no
  longer gets a top-level field's options; JPEGs with over 64 KB of metadata are accepted.
- `WebFormMapper.ToEntity` skips fields made read-only by a configurator.
- The HTML sanitizer no longer drops everything after a dropped void element (`embed`, `frame`) or a lone `<option>`.
- The template scanner no longer goes quadratic on long lines.
- A timeout in an audit sink, session store, notifier, data sweep or identity-provider purge no longer stops the host.
- Body readers and `WebWebhookVerifier` honour `security.limits.maxBodyBytes`.
- Realtime: one failing lookup no longer aborts a check round; a message published during resume is sent once; a late
  `close` from a replaced client connection no longer opens duplicates.
- Fragment-cache background refresh failures are logged, and waiters survive a cancelled first caller.
- Dashboard: quick moves no longer fail with a spurious 409; saving no longer deletes items the caller can't see; null
  fields give 400 instead of 500.
- Client: `data-wl-form` with `method="get"` works; Back over an in-page `#anchor` no longer reloads the page; widgets
  sharing a URL no longer cancel each other; cancelled requests show no error toast; removing a repeater item unmounts
  its modules.
- A theme sync drops every theme cache, not only templates; theme caches compare paths as the platform does.
- Bot verification no longer leaks a lookup when the client aborts.
- The static exporter lists unsafe percent-encoded paths in `Skipped` instead of aborting the export.

### Changed

- New members with default implementations: `IWebSessionStore.UpdateAsync`,
  `IWebUserExternalLoginStore.RemoveExternalLoginsAsync`, `IWebCredentialValidator.ValidateUserAsync`,
  `IWebCmsEntryAccess.SameForEveryAnonymousReader`.
- New APIs: `WebOidcGrant.TenantId`/`Issuer`, `WebOidcClient.MayIntrospectAnyToken`, `WebOidcEndpoints.RequestTenantId`,
  `WebIdentity.ExpiresAt`, `WebRealtimeIdentity.ExpiresAt`, `WebPermissionService.ResolveAsync(WebIdentity)`,
  `WebOutboundSender.CreateGuardedHandler()`, scoped-factory `request.Cache.GetOrAddAsync` overloads,
  `IWebThemeCache`, `WebSitemapService.GetListedCountAsync`, `WebDashboardLayouts.MergeHidden`,
  `WebFormMapper.ToEntity(submission, entity)`, `WebFieldValidator.Validate` with posted values,
  `WebFormRenderRequest.OptionsKey`, `TemplateEncodingContext.Comment`.
- `http.request` `key`: only GET/HEAD cancel an earlier request with the same key; other methods queue.
- CMS `tenant_id` columns hold 128 characters like the other tables (the `production` schema sync widens them).
- Anonymous realtime visitors belong to the host's tenant.

### Breaking

- **Templates** that were already unsafe now fail to parse: `{partial}`/`{rendersection}`/`{section}` inside a tag,
  attribute, comment, script, style, textarea or title; a block or markup directive inside a comment or RCDATA/RAWTEXT
  element; a value after `{if}`/`{switch}` branches that end in different places; a `{foreach}` body that doesn't end
  where it starts.
- **`RefreshAsync` after a security change** keeps the session only if the request confirmed the stamp first: load the
  user with `request.Auth.GetCurrentUserAsync()` before changing it.
- **User stores** (Data, in-memory) ignore `FailedAccessCount`/`LockoutEnd` in `UpdateAsync`; use `IWebUserLockoutStore`.
- **Introspection** of other clients' tokens returns `{"active":false}` until the client sets `MayIntrospectAnyToken`.
- **Site-wide OIDC clients with an issuer resolver**: tokens work on the tenant host that issued them, not the root host.
- **Endpoint-less middleware** now gets 413 over `maxBodyBytes` and 403 for unsafe requests with WebLogic cookies and
  no CSRF token.
- **Realtime**: operators with a tenant no longer get tenant-less `Internal` notices; a tenant-less identity on a
  tenant's host connects as anonymous.
- **CMS output caching** turns off with a custom access rule until it opts in.
- **Theme asset URLs** whose letter case differs from the file name return 404 on Windows and macOS, as on Linux.
- **Forms**: a private options provider renders its select empty for visitors who may not read it; autocomplete fields
  with fixed options only accept those options.

## 5.1.29-preview (2026-12-20)

The December 2026 security audit, and an option to switch the culture by form post only. Two small API changes,
listed under Breaking.

### Security

Fixes from the December 2026 security audit. Every one comes with a regression test.

- **Templates: `{{legacy}}` tokens and bare loop items `{item}` / `{alias}` were checked against a stale context.**
  The literal text before them was fed to the context tracker only afterwards, so `<script>var a={{v}};</script>`,
  `<a {{x}}>` and `href="{item}"` were accepted and HTML-encoded instead of refused or URL-checked. They now see the
  context they land in, like every other token. Templates that put such a token in a script, a tag body or an
  unquoted attribute now fail to parse, with a message naming the problem.
- **Templates: `|json` inside a quoted script string is refused.** `|json` writes its own quotes, which closed the
  surrounding string literal (`"{model:v|json}"`). Remove the quotes, or use `|js` inside them.
- **Templates: `</scripture>` no longer ends a script.** Only `</script` or `</style` followed by whitespace, `/` or `>`
  leaves the raw-text element, as in browsers.
- **Uploads: text files starting with `<` were stored as `text/html`.** `.txt`/`.csv`/`.md`/`.json` files that look
  like markup are accepted as text, but `WebUploadedFile.DetectedType` (and so the stored content type) said
  `text/html`, which storage or a CDN serving inline would run. It is `text/plain` now
  (`FileSignatureSniffer.StoredType`).
- **Uploads: a BMP header with the smallest height crashed the request** (`Math.Abs(int.MinValue)`); it is now not an
  image.
- **Forms: `ToEntity` cleared the entity's values of read-only fields.** Read-only fields are never bound, so the
  mapper copied their defaults over the entity. They are skipped now.
- **Data: an API key revoked during a "last used" update could come back.** The update read the key and wrote it back
  unconditionally; it now only writes over the row it read, and re-reads after a concurrent change.
- **Identity provider: approving a pending request skipped the fresh sign-in.** A request sent to sign in again
  (`prompt=login`, `prompt=select_account`, `max_age`) could be posted to `/connect/authorize/consent` straight away;
  the approval now checks the sign-in time again, and only clients that ask for approval accept one. A pending request
  is spent before its code is issued, so two concurrent approvals no longer both get a code.
- **Identity provider: opaque access tokens worked on every tenant.** `wlat_` tokens are found by their hash, and
  nothing compared their client's tenant with the host's issuer; they now only count where they were issued, like
  JWTs (bearer authentication, userinfo, introspection). Bearer identities of client-credentials tokens carry the
  client's tenant. `WebOidcTokenService` takes `WebOidcClients` (DI supplies it).
- **API keys without a tenant worked on every tenant.** A key with no `TenantId` of its own now belongs to its owner's
  tenant: it fails on other tenants' hosts and its identity carries the owner's tenant.
- **CSRF: a token from before sign-in worked after it.** The pre-session cookie is now always removed at sign-in, and
  its token is accepted only while no user is signed in.
- **Forwarded headers: `X-Forwarded-Host` must be a host name.** Values with paths, user info or other characters are
  ignored, and a malformed one no longer throws.
- **Steam sign-in: an assertion could be used twice.** Each `openid.response_nonce` is spent once Steam confirms it
  (`IWebOneTimeUseStore`), duplicated `openid.*` parameters are refused, and Steam's answer is size-limited.
- **Outbound HTTP: redirects, response sizes and addresses.** The external-login, OIDC metadata and bot-range clients
  no longer follow redirects, read at most a fixed size, and the bot-range client connects through the same
  public-address check as webhooks. NAT64 (`64:ff9b::/96`) and 6to4 (`2002::/16`) addresses are checked by the IPv4
  address inside them, and the IPv4-compatible, Teredo and other special IPv6 ranges count as non-public. A tenant
  issuer template (`{tenantid}`) must stay on the authority's origin. Bot range files cannot list very wide or
  non-public networks.
- **Realtime: an empty `Origin` (`null`) passed the origin check, and a message could be split into endless empty
  frames.** Both are refused; a message of more than 64 frames closes the socket.
- **Accounts: a suspended or disabled user could still finish a password change, refresh a session or re-authenticate
  with a passkey.** All three now check the account first.
- **JWTs: without `AllowedTypes`, every `typ` except `at+jwt` passed.** A logout token (`logout+jwt`) signed with the
  same key could pass as an ID token. The default now accepts only no `typ` or `JWT`; set `AllowedTypes` for others.
- **Identity provider: a malformed client secret hash in configuration threw on every token request.** It now never
  matches.
- **Two-factor enrollment: confirming the same enrollment twice at once enrolled twice.** The enrollment token is now
  spent before the secret is saved, and a second confirmation fails.
- **Client: HTML swapped into the page is defused more thoroughly.** Nested `<template>` contents (which repeaters
  clone), `<base>`, `<meta http-equiv>`, `<object>`, `<embed>`, `srcdoc` and SVG animations of links are removed.
  Widget, dashboard and passkey responses that a redirect answered from another origin are not swapped in and their
  commands do not run, and passkey begin/finish URLs must be on the site.
- **Startup: an in-memory passkey store is refused outside Development**, like the other account stores, and a
  credentialed CORS policy whose `SetIsOriginAllowed` accepts any origin is refused.
- **Templates: blocks nested more than 64 deep fail to parse** instead of overflowing the stack.
- **Markdown `Link` headers carry the escaped path.** A decoded path such as `/a%3E;rel=preload` added its own link
  parameters.
- **Git themes: `ThemeSubPath` must stay inside the clone.** A sibling folder sharing the clone's name as prefix, a
  rooted path or a link inside the repository no longer works.
- **Themes: `{asset:…}` URLs were cached across themes**, so a previewed theme's URL could reach other visitors. The
  cache is per theme and bounded, assets of a previewed or selected theme are sent `private, no-store`, and preview
  and theme selectors only accept sibling folders with a `theme.json` that are not links.
- **Forms: provider choices inside repeaters were not checked**, and repeater fields got no provider options. Both
  work now. HTTP lookup providers answer the terms `.` and `..` with nothing, so they cannot climb the upstream path.
- **Dashboards: the layout API returned default widgets the caller may not see**, with their instance ids and
  parameters. Layouts now only list widgets the caller may use.
- **CMS: an old slug redirected to its entry's new slug even when that entry was taken down or the reader may not read
  it**, which told the new slug. It now answers 404 then.
- **CSRF: `AllowCrossSitePost()` no longer waives the token when the browser sends the session cookie.** It only
  skips the origin and `Sec-Fetch-Site` checks, as documented; a cookie-authenticated post still needs the token.
  Endpoints that must accept posts from other sites with no token at all (OAuth token, revocation and
  introspection endpoints) use the new `WithoutCsrf()`; the identity provider's endpoints do.
- **External logins: a provider identity linked to one account can no longer be linked to another.**
  `WebExternalLoginFlow.LinkAsync` returns a `Result` and fails with `weblogic.auth.external_login_taken`
  (409) when the identity belongs to someone else; the in-memory, data and sample stores add links atomically.
- **E-mail verification links are bound to the address they were sent to.** A link no longer confirms an address set
  later; links sent before this version stop working (send a new one).
- **OIDC: a refresh-token retry within the grace window returns nothing once the account is disabled.**
- **Signing key files are created readable by the owner only** (`0600`) on Linux and macOS.
- **Form wizards: the protected state is bound to the tenant and the signed-in user**, so it cannot be replayed by
  someone else.
- **CMS: preview links can be revoked** (`POST …/entries/{id}/preview/revoke`, `RevokePreviewsAsync`), and
  unpublishing an entry revokes its preview links. A malformed JSON body answers 400 instead of 500.
- **Data stores: audit columns are truncated to their size**, and login throttle keys longer than the column are
  hashed, so long user names can no longer share a throttle bucket or fail the insert.
- **OpenAPI: unknown versions answer 404 without adding a cache entry each.** Theme text resources refuse a
  `locales` folder that is a link.
- **Markdown: e-mail autolinks follow the URL policy, and `\\host` style links count as other sites.** The HTML to
  Markdown converter (`/page.md`) only writes links and images with allowed schemes, escapes brackets and
  parentheses in labels and URLs, and its patterns have a time limit (the page is sent as HTML when it runs out).
- **Client:**
  - `navigate()` ignores another site's URL unless called with `{ external: true }`.
  - The realtime URL must be on the site.
  - Server messages cannot pose as the client's own `realtime:status` and `realtime:message` events.
  - Form values and field errors named `__proto__` or `constructor` stay plain fields.
  - Partial navigation adopts the style nonce from `style-src` only, into the element and not its attribute.
  - Malformed fragment ids no longer throw.
- **The browser test bundle (`weblogic.tests.*`) is only served where its test page is (Development)**, and the test
  page encodes what it writes.
- **Bots: the verification cache trims old entries** instead of emptying itself at 10,000 addresses.
- **Static export: only inline blocks that carried the page's nonce are hashed** into the exported policy.
- **HTML tokenizer: `<!-->`, `<!--->` and `--!>` end comments, and `<script/>` still opens a script, as in
  browsers.** The theme checker does not follow links. The iframe `FrameSandbox` documentation names the risk of
  framing this site.
- **Realtime: API keys and OAuth grants revoked on another node close this node's connections** within
  `realtime.sessionCheckSeconds`, and a ticket whose key or grant was revoked opens nothing. The identity provider
  registers an `IWebRealtimeGrantCheck` for this.
- **Localization: the culture switch takes a form post, and `localization.switchRequiresPost` makes it the only
  way.** Links to the switch path then answer 405, so another site cannot change a visitor's language. Off by
  default.
- **Output cache: every cached response gets a fresh CSP nonce.** The page's stored nonce is rewritten in the HTML
  on the way out, instead of every visitor sharing it for the cache lifetime.

### Breaking

- **`WebExternalLoginFlow.LinkAsync` returns `Task<Result>`**: check it, a link can now be refused (see Security).
- **`AllowCrossSitePost()` keeps the CSRF token for cookie sessions**; use `WithoutCsrf()` for endpoints that take
  no token at all.

## 5.1.28 (2026-12-19)

### Fixed

- **Concurrent writes of different new keys could deadlock on MySQL** (one-time-use keys, rate-limit buckets, sessions and
  the other upsert-backed stores): CodeLogic.Data 5.0.146 inserts first and treats a duplicate key as "already there",
  instead of a `SELECT … FOR UPDATE` that gap-locked the range where a new key would go. A burst of sign-ins or new
  sessions no longer risks an occasional 503 after the deadlock retries ran out.

### Changed

- CodeLogic.Data 5.0.146 (from 5.0.145).

## 5.1.27 (2026-12-19)

### Fixed

- **Sitemaps and feeds showed as run-together text in Chrome.** XML responses got the site CSP, which allows only
  nonced styles, so the browser's XML viewer could not style its tree. `application/xml`, `text/xml` and other `+xml`
  types (RSS, Atom; not XHTML or SVG) now get `default-src 'none'; style-src 'unsafe-inline'; frame-ancestors …; sandbox`:
  the viewer works and no script can run in them. Crawlers never cared; this only changes what a browser shows.
- **IndexNow could split one `Submit` call across two posts** when `IndexNowDelaySeconds` is 0: the sender read the
  queue while the call was still writing it, posted the first URL, then posted it again with the rest. A call is now
  always posted whole.

## 5.1.26 (2026-12-19)

### Added

- **`AllowedClasses`** (`WebHtmlSanitizerOptions`): exact class names the sanitizer keeps, next to
  `AllowedClassPrefixes`. A prefix only matches longer names, so classes an editor writes as they are (`small`, `bi`)
  could not be kept without allowing every class that starts the same way.
- **`RequireAnyPermission(...)`** on routes and groups: the user needs at least one of the listed permissions (wildcards
  grant). Each call adds a set; `RequirePermissions` still needs all. Shown in the explorer (`anyPermissions`) and OpenAPI.
- **`EvictsCacheTags(...)`** on routes and groups: after a successful unsafe request (POST, PUT, PATCH, DELETE answered
  below 400) the route evicts those tags from the output and fragment caches and the CDN, without calling
  `IWebCacheInvalidator` itself.
- **`IWebHttpStatus`**: an exception implementing it is answered with its status (and the status page) and logged as a
  warning instead of an unhandled error; a null status keeps the 500.
- **`WebDataException`** (CodeLogic.WebLogic.Data): the data stores' failures carry the CL.Data `Error` and `Code`, and
  answer 503 (unavailable, pool exhausted, timeout, lock wait, deadlock, aborted transaction), 409 (duplicate key) or 400
  (value out of range) instead of 500. `WebDataDatabase.Failure(error)` builds it.

### Fixed

- **Cancelled data-store operations were logged as unhandled errors.** A visitor who went away mid-request got a
  `[ERROR] Unhandled exception` and a 500 from the stores (`data.cancelled` became an `InvalidOperationException`);
  it is now an `OperationCanceledException`, which the boundary treats as a closed connection.
- **Output cache: one aborted request failed every waiting request.** Locking let concurrent misses wait for the first
  request's render; when that visitor disconnected, its cancellation failed them all with 500. Locking is now off (a
  cold page renders a few times instead).
- **`rateLimits.policies` in config dropped the built-in `login`, `api` and `forms` policies** (WebLogic's own routes
  then failed with 500 "unknown-rate-limit-policy"). They always exist now; a listed policy with the same name changes
  them.
- The response hardener no longer logs "Handler-set 'X-Content-Type-Options' replaced" for every client asset when the
  handler set the value the policy writes anyway.

## 5.1 (2026-12-19)

5.1 breaks several 5.0 APIs and defaults on purpose. Read [Upgrading to 5.1](docs/guides/upgrading-to-5.1.md);
pin `5.0.*` until you have. Startup names the replacement of every removed setting.

### Dependencies

- CodeLogic.Data and its providers `5.0.145`, CodeLogic.Storage `5.0.139`, CodeLogic.Mail `5.0.142`. CodeLogic stays at
  `5.0.37` and the other CodeLogic.Libs at `5.0.132` (their latest). Tests use Microsoft.NET.Test.Sdk `18.13.0`.

### Added

- **Upload limits per request and per field total.** `[WebFile]` limits were compile-time constants and limited single
  files only. `IWebUploadRules` (`web.UseUploadRules<T>()`) decides a file field's rules per request (per tenant, plan or
  quota), and `WebFileRules.MaxTotalBytes` / `[WebFile(MaxTotalBytes = …)]` limits all files of a field together
  (message key `forms.filesTooLarge`). Without them nothing changes.

- **CMS: who can read an entry.** `IWebCmsEntryAccess` (`web.UseCmsEntryAccess<T>()`) lets an app keep published
  entries for signed-in readers or staff. It applies to pages, Markdown copies, listings, the delivery API, the sitemap
  and `llms.txt`; the default keeps everything public.

- **Identity provider for multi-tenant sites.** Clients came only from `AddClient` and there was one issuer, so a site
  whose tenants each have a host could not give each tenant its own apps. `IWebOidcClientStore`
  (`web.UseOidcClientStore<T>()`) serves clients created at run time; clients that fail the checks of registered ones
  are ignored. `WebOidcClient.TenantId` binds a client to a tenant: on any other tenant's host it is unknown (authorize,
  token, revoke, introspect, end-session). `IWebOidcIssuerResolver` (`web.UseOidcIssuerResolver<T>()`) gives each tenant
  its own issuer, so discovery, `iss`, `aud`, logout tokens and token checks follow the host and a token from one
  tenant is not valid at another. With an issuer resolver, `PublicBaseUrl` is no longer required at startup, and an issuer may use `http` on a `*.localhost` name (development). Without them nothing changes.

- **User listing for admin screens.** `IWebUserListStore.ListAsync(tenantId, search, skip, take)` lists the users of one tenant scope (in-memory and data stores).

### Fixed

- **Partial navigation never swapped under Trusted Types.** The client assigned the text of the `wl-config` script,
  which `require-trusted-types-for 'script'` blocks, so every navigation fell back to a full load. Nodes of the fetched
  page are now moved into the document (cloned JSON data blocks were violations too), and `<style>` blocks get the
  document's nonce. Partial navigation also now: loads in full a page that needs a script or stylesheet the document
  has not loaded, or a download; lets any `preventDefault()` on the page win (the handler is on `window`); does not add
  a history entry when a back/forward step falls back; and passes the fetched `document` in `navigate:end`.

- **E-mailed account links on multi-tenant sites.** Verification, password-reset, e-mail-change and magic-link e-mails always
  linked to the single `PublicBaseUrl`, so a tenant with its own host got links to another host. `IWebAccountLinkBase`
  (`web.UseAccountLinkBase<T>()`) chooses the address per tenant; `WebAccountService.BuildLink` takes an optional tenant id.
  The default keeps `PublicBaseUrl`.

- **Plain forms in dark themes.** `weblogic.css` hard-coded a white `.wl-input` background (and light-mode error/help/border colours), so a dark theme got white inputs. The colours are now CSS custom properties with the old values as defaults (`--wl-input-bg`, `--wl-input-text`, `--wl-input-border`, `--wl-border`, `--wl-muted`, `--wl-error`, `--wl-error-bg`, `--wl-error-border`, `--wl-error-text`).

- **One person can have an account in two tenants.** User names and e-mail addresses were unique across the whole
  user store and sign-in looked a user up without the tenant. The new optional `IWebUserTenantStore` makes both
  unique per tenant and sign-in, registration, e-mail change, password reset and magic links look inside the
  request's tenant (a user without a tenant still works on every tenant). `DataWebUserStore` and
  `InMemoryWebUserStore` implement it; `wl_users` gains `tenant_scope` with unique indexes on (scope, name) and
  (scope, e-mail) in place of the two global ones. Existing 5.1 preview databases: drop the old unique indexes
  `normalized_user_name` and `normalized_email` after the schema sync. New overloads
  `RequestPasswordResetAsync(email, tenantId, ct)` and `RequestMagicLinkAsync(email, tenantId, ct)`.

### Breaking

- **`siteOrigins` replaces `security.csrf.trustedOrigins`.** One list of this site's own origins (with
  `PublicBaseUrl`'s), trusted for CSRF, passkeys and realtime. Other applications get a CORS policy:
  `web.AddCorsPolicy(name, ...)` registers it with ASP.NET and, when it allows credentials, trusts its origins
  for CSRF on the routes that use it only. A route naming an unregistered CORS policy stops startup.
- **Trusted Types enforced.** The CSP requires Trusted Types (`trusted-types weblogic`); the client parses
  server HTML through its `weblogic` policy and now also strips `on*` handlers and script URLs.
  `security.headers.trustedTypes` (`enforce`, `report-only`, `off`) and `trustedTypesPolicies` for app scripts.
- **Realtime tickets are single-use** (spent through `IWebOneTimeUseStore`).
- **The HTML sanitizer drops `class`** except names with an allowed prefix (`AllowedClassPrefixes`, default
  `language-`) or listed by name (`AllowedClasses`, empty by default; a prefix only matches longer names, so exact
  names such as `small` or `bi` could not be kept before 5.1.26).
- **`auth.requireConfirmedEmail` defaults to `true`** (accounts without an e-mail address are not affected).
- **JOSE code moved to the core** (`CL.WebLogic.Security.Jose`): `WebJwt`, `WebJsonWebKey`, `WebJwtValidator`,
  `WebOidcMetadata`. ID token validation refuses `at+jwt` tokens; discovery uses the `weblogic-oidc` HTTP client.

### New

- `web.AddJwtBearer(...)`: JWT access tokens from any OpenID Connect issuer, validated in-house (RFC 9068 `typ`,
  JWKS rotation with a refresh limit). `WebTestTokenIssuer` in the testing package fakes an issuer.
- `IWebSiteOrigins` / `web.UseSiteOrigins<T>()` for per-tenant origins.
- **OpenAPI 3.1**: `/_weblogic/openapi.json` and `/_weblogic/openapi/{version}.json` (the explorer's access rule),
  with schemas from `JsonSchemaExporter`. Routes describe themselves with `Accepts<T>()`, `Produces<T>()`,
  `ProducesProblem(...)`, `WithQueryParameter(...)` and `ExcludeFromOpenApi()`.
- **Sitemaps**: streamed writing, a sitemap index with `/sitemap-{n}.xml` files past `MaxEntries`, several providers
  (`AddSitemapProvider<T>()`) with `IWebSitemapProvider.StreamEntriesAsync` and per-tenant `WebSitemapRequest`,
  hreflang alternates and images, gzip, an HTML sitemap (`ServeHtml`, optionally themed), and IndexNow
  (`IndexNowKey`, `IWebIndexNow`, `/{key}.txt`).
- **Crawlers and AI agents** ([guide](docs/guides/bots.md)): robots.txt presets for AI training, AI search and AI
  assistant fetches from an updatable bot catalog, `Content-Signal`; `WithRobots(...)` for `X-Robots-Tag`;
  `web.AddLlmsTxt(...)`; `WithMarkdown()` serves pages as Markdown at `{path}.md` (and optionally for
  `Accept: text/markdown`); crawler verification by published IP ranges and forward-confirmed reverse DNS, with
  `request.Security.Bot`, a rate-limit bucket per verified crawler, `RateLimitPartition.Bot` and
  `IWebBotSignatureVerifier` for signed (RFC 9421) requests. `WebSitemapService.GetEntriesAsync` and
  `WebSitemapEntry.Title`/`Description`.
- **Speed**: Speculation Rules (`performance.speculationRules`, served from `/_weblogic/speculation-rules.json`),
  preload `Link` headers for a page's stylesheets and fonts (CDNs send them as 103 Early Hints), precompressed
  (Brotli/gzip) theme assets, CDN `Cache-Tag`/`Surrogate-Key` headers with `IWebCdnPurger`
  (`web.AddCdnPurger<T>()`), `stale-while-revalidate` for public responses and in the fragment cache
  (`WebFragmentCacheOptions.StaleFor`), and `WebStaticExporter` for static pre-rendering with hash-based CSP and a
  `_headers` manifest. The output cache now also varies by the selected theme.
- **Template inheritance**: `{extends:path}`, `{block:name}…{/block}` and `{parent}`, resolved at load time for
  every engine (build-time compiled themes included).
- **Derived themes**: `theme.json` with `"parent": "base"`; templates, assets and texts fall back through the chain,
  and `{extends:parent}` extends the parent theme's version of the same template.
- **Theme settings**: typed settings in `theme.json` (color, length, number, font, url, text, boolean, choice),
  values in `theme.settings`, `{theme:name}` and `{theme_css}` (CSS custom properties in a nonced style block).
- **Theme selection and preview**: `IWebThemeSelector` per request; `/_weblogic/theme/preview` lets users with
  `weblogic.theme.preview` preview a theme in their own session.
- **Conditions** combine with `and`, `or` and `not`; quoted comparison values may contain spaces.
- `WebThemeChecker` also checks `theme.json` chains and `{extends}` chains; `TemplateTestRenderer.Loader` renders
  through any loader.
- **API versions**: `MapApiVersion("v1")` groups routes under `/api/v1`; `.Deprecated(since, sunset, link)` sends
  `Deprecation`, `Sunset` and `Link: rel="deprecation"` headers.
- The output cache varies by `Origin`; the theme asset memory cache is bounded to 64 MB; readiness is unhealthy
  when country rules have no GeoIP.

- **Faster rendering, much less garbage.** A page renders through pooled `StringBuilder`s, a layout appends the page
  body and sections builder to builder instead of through an intermediate string per layer, forms and their controls
  use pooled builders too, the `{weblogic_scripts}` configuration JSON is serialized once per configuration instead of
  per request (a one-shot flash message is never cached), and `PageResult` encodes the finished page to UTF-8 straight
  from the buffer into the response instead of first copying it into one large string. A rendered page allocates about a
  third of what it did (StarterWebsite, per request: `/` ~95 KB to ~34 KB, `/account/login` ~94 KB to ~39 KB, `/forms`
  ~235 KB to ~78 KB) and the heavier pages serve 10-25% more requests per second. Output is unchanged.
- New: `IWebTemplateRenderer.RenderBufferedAsync` returns a `RenderedTemplate` (dispose it after writing) so a custom
  result can do the same. The default implementation renders to a string, so existing implementations keep working.
- Regexes that are built at run time are now reused: path globs (widget placement, sitemap exclusions) are compiled
  once, and a form field's `Pattern` is parsed once per validator instead of per request. Form field override templates
  no longer allocate their path on every field.
- Version labels in the docs, README, package description and sample theme now say 5.0.

- **OpenID Connect provider** (new add-on `CodeLogic.WebLogic.Identity`): `web.AddIdentityProvider(...)` lets other apps
  sign in with the site's accounts. It supports authorization code with PKCE (S256, always), pushed authorization
  requests, `iss` in the response, refresh token rotation (a retry within 3 s gets the same answer, any other reuse
  revokes the grant), client credentials, discovery, an ES256 JWKS with scheduled rotation and data-protected private
  keys, userinfo, revocation, introspection, RP-initiated logout (asks first without `id_token_hint`) and back-channel
  logout. Access tokens are short-lived `at+jwt` by default and opaque per client or for sensitive scopes. Tokens are
  checked against their grant and the user's security stamp on every use. See
  [Identity provider](docs/guides/identity-provider.md).
- **CMS** (new add-ons `CodeLogic.WebLogic.Cms` and `CodeLogic.WebLogic.Cms.Data`): `web.AddCms(...)` adds content
  types rendered by the theme (optionally output-cached), revisions with version checks, sanitized bodies, publishing, slug changes that leave
  flattened 301 redirects (A→B→C becomes A→C), preview links bound to tenant, entry, revision and expiry (`no-store`,
  `noindex`, `no-referrer`), and a delivery and management API (permissions, plus the `cms:write` scope for tokens and API keys).
  Publishing evicts cache tags (and CDN purges), updates the sitemap and llms.txt, submits IndexNow and sends signed
  webhooks. `UseCmsDataStore` keeps content in MySQL, PostgreSQL, SQL Server or SQLite. See [CMS](docs/guides/cms.md).
- `WebDataCollations` is public and `AddDataTables` adds an add-on's tables to the startup schema sync.
- **Outbound sender**: `IWebOutboundSender` sends server-to-server notifications (back-channel logout, webhooks) over https
  to public addresses only. The address is checked when connecting, after DNS, so rebinding to an internal address
  fails. It has a bounded queue, retries and a circuit breaker per host (`outbound` settings). `WebNetworkPolicy.IsPublic`
  also covers CGNAT, documentation, benchmarking, multicast and reserved ranges.
- **Realtime closes on account changes**: a changed security stamp (`SecurityStampChangedEvent`, published on password,
  e-mail, passkey and two-factor changes) closes the user's connections. A revoked OAuth grant (`WebGrantRevokedEvent`,
  matched on the identity's `grant_id` claim) closes the connections opened with its tokens.
- `UserSignedOutEvent.SessionCreatedAt` tells which sign-in ended.
- `WebClusterContract` lets add-ons add stores to the cluster readiness check (the identity provider registers its
  grant and signing key stores).
- `ManualTimeProvider` (Testing) runs timers: `Task.Delay(…, clock)`, `PeriodicTimer` and timed cancellation fire
  when `Advance` reaches them.

### Fixed (5.1)

- Fragment cache: an expired entry's eviction callback, which runs later on the thread pool, could untag the key after
  a new value was stored under it, so evicting the tag no longer removed the new value.

## 5.0 (2026-11-10)

The first stable 5.0 release, published the day .NET 11.0.0 was released. The `5.0.x-preview` packages before it
were built with .NET 11 release candidates and CodeLogic previews.

- **Fix: pages served from the output cache had every script and style blocked by the browser.** The cached HTML kept
  the nonce of the request that rendered it, while each hit got a new nonce in its `Content-Security-Policy` header.
  A hit now answers with the nonce the page was rendered with. (The nonce is therefore shared by the visitors who get
  that cache entry, for as long as the entry lives.)
- Built with the released .NET 11 SDK (`11.0.100`; `global.json` no longer accepts prerelease SDKs), on stable
  CodeLogic `5.0.37` and stable CodeLogic.Libs packages. Published packages depend on CodeLogic `[5.0.37, 6.0.0)`.
- CodeLogic.Data: an entity-cache fix (a transaction that mixed a write by key with a
  set-based write on the same table could leave stale key lookups cached), compiled queries no longer plan again for
  every transaction or tenant view, and reads, cache hits and writes allocate less.
- Update to CodeLogic `5.0.35-preview` (libraries are disposed after they stop) and CodeLogic.Libs `5.0.118-preview`
  / CodeLogic.Data `5.0.119-preview`: MySQL and PostgreSQL connections are reset only when they carry session state,
  key lookups and the entity cache are faster (an update by key keeps the other rows cached), and NetUtils and
  TwoFactorAuth return `Result<T>`.
- TOTP validation, country rules and DNSBL reputation use the `Result<TotpMatch>`, `Result<IpLocation>` and
  `Result<DnsblCheck>` APIs; a failed or incomplete DNSBL check is still cached only briefly.
- Update CodeLogic.Libs dependencies to `5.0.117-preview`, including the completed security audit
  fixes for storage, two-factor authentication, mail and network utilities.
- Handle GitHelper repository registration and lookup results when synchronizing Git themes.
- Publish development outbox notifications to `Messages` only after their `.eml` file is written.

WebLogic 5.0 follows CodeLogic 5.0 and has no compatibility layer. See
[Upgrading to 5.0](docs/guides/upgrading-to-5.md).

### Breaking

- **.NET 11, C# 15 and CodeLogic 5.0.** Every package targets `net11.0` and depends on
  `CodeLogic` 5.x; all CodeLogic and WebLogic packages move together.
- **Strong-named.** Every assembly is signed with the shared CodeLogic key.
- **`CodeLogic.WebLogic.Data` replaces `CodeLogic.WebLogic.MySql`.** CL.MySQL2 is gone in CodeLogic 5; the
  stores now run on the provider-neutral CL.Data core (MySQL, PostgreSQL, SQL Server or SQLite) and the app
  references and loads one provider. Renames: `UseMySqlStores` → `UseDataStores(connectionName = "Default")`,
  `PersistKeysToMySql` → `PersistKeysToDatabase(connectionName = "Default")`, `WebMySqlOptions` →
  `WebDataOptions` (`ConnectionId` → `ConnectionName`), `WebMySqlStores` → `WebDataStores`, `MySqlWebXxx` →
  `DataWebXxx`, namespaces `CL.WebLogic.MySql.*` → `CL.WebLogic.Data.*`. The connection is configured in
  `config.data.json` instead of `config.mysql.json`. Tables keep their `wl_*` names, but on an existing MySQL
  database CL.Data's column types differ (`DATETIME` → `DATETIME(6)`, `TEXT`/`MEDIUMTEXT` → `LONGTEXT`): under
  `syncMode` `production` this is logged as drift and not applied.
- `WebLogicConfigAppliedEvent`, `WebLogicRestartRequiredEvent`, `WebContributorRegisteredEvent` and
  `WebContributorRemovedEvent` are sealed.

### Added

- **`WebResult.Problem(Error? error)`** and **`WebErrorStatus`**: a failed CodeLogic result becomes a response
  whose status follows the error's kind (validation 400, unauthorized 401, not found 404, conflict 409,
  unavailable 503, timeout 504, internal 500). An internal error's message is never sent.
- **`WebAuthErrorCodes`** (`CL.WebLogic.Auth.Accounts`): the auth and account error codes as constants.
- The database stores read the primary and never the CL.Data entity cache, and keep keys case-sensitive on
  every database (`utf8mb4_bin` on MySQL, `Latin1_General_100_BIN2` on SQL Server). Their tests run on SQLite
  always and on MySQL, PostgreSQL and SQL Server in CI.

### Changed

- Builds against **CodeLogic 5.0.34-preview** and **CodeLogic.Libs 5.0.116-preview**, which carry the
  2026-11-01 security audit fixes (masked config secrets never persisted, owner-only config files on Unix,
  credentials on GitHelper push/pull scoped to the configured host, primary-pinned CL.Data bookkeeping reads,
  validated backup restores, control characters rejected in CL.Storage paths, stricter CL.Mail headers and
  attachments). No WebLogic API changes. Behaviour to note: CL.Storage local connections need an absolute
  `rootPath`, and `CodeLogic.Development.json` is chosen by `ASPNETCORE_ENVIRONMENT`/`DOTNET_ENVIRONMENT`, not
  by an attached debugger.
- Locks use `System.Threading.Lock`.
- Schema sync at startup follows the CL.Data connection's `syncMode`; changes the mode does not allow are
  logged as drift, never applied.

### Fixed

- **StarterWebsite** showed a wrong current password error on the new-password field.
- **Database stores no longer ignore a failed transaction commit**; it fails the call like any other error.

### Docs

- New guides: Database stores (replaces MySQL stores), Upgrading to 5.0.

## 4.9.16-preview (2026-10-30)

### Added

- **`Theme.AssetsBaseUrl` serves theme assets from a CDN or bucket.** When set to the absolute URL of an uploaded
  copy of the assets folder, `{asset:}` writes `{base}/{path}?v={fingerprint}` and the origin joins the CSP's script,
  style, font and image sources. The site still serves `/assets` (hard-coded links, plugin assets). Empty by default;
  follows live config changes. `WebSecuritySettings.BuildPolicy` builds a CSP with those sources plus a route's.

## 4.9.15-preview (2026-10-30)

The new features below are opt-in: with no configuration, existing apps behave and render as before.

### Security

- **`RequirePolicy` makes a route require sign-in.** It did not clear `AllowAnonymous`, so a route in an
  `AllowAnonymous()` group skipped its policy. Anonymous routes that still carry groups, permissions,
  policies or step-up now log a warning at startup.
- **Spent account links cannot be replayed.** One-time use was keyed on the token text, and DataProtection
  accepts the same token with extra whitespace or `=` padding, so a used magic link worked again.
- **No template values inside JavaScript template literals.** `|js` left `${…}` executable inside
  `` `…` ``; such values are now parse errors. Quotes in `//` and `/* */` comments no longer confuse the
  `|js` quote check.
- **`ChangePasswordAsync` needs a signed-in browser session** and checks the current password through the
  sign-in throttle and lockout. An API key or bearer token plus the password could change it and get a
  fresh session cookie without the second factor.
- **A locked account answers `LockedOut` for any password.** Only the right password said so, which made
  guessing during a lock free.
- **A user name may not equal another account's e-mail** (or the reverse); sign-in matched either and could
  pick the wrong account.
- **Steam** requires the identity fields in `openid.signed` and a response nonce at most five minutes old.
- **Widget placement rules hold everywhere.** A widget left at `Dashboard = true` skipped its placements'
  access rules at the widget endpoint and on dashboards; dashboard items may not reuse a placement's
  instance id.
- **Theme files behind a link in any folder below the theme root are refused** (only the file and its
  parent folder were checked).
- **Realtime:** `maxConnectionsPerClient` counts IPv6 clients per prefix like the rate limits, and revoking
  an API key closes the connections opened with it. Incoming WebSocket messages are limited per connection
  (`realtime.incomingMessagesPerMinute`, 120); a client sending more is closed with 1008.
- **Probe paths match whole segments** (`/health` no longer exempts `/healthcare`).
- **A response carrying a CSRF token is always `no-store`**, even when the handler set its own `Cache-Control`.
- **Uploads with an extension WebLogic has no signature for** (for example `.svg`, `.html`) refuse programs
  and anything that starts like markup, as the sniffer's documentation already promised.
- **Removing a passkey changes the security stamp**: sessions signed in with it end at their next check;
  `request.Auth.DeletePasskeyAsync` keeps the current one.
- **API key revocation is sticky**: both built-in stores keep `RevokedAt` when a concurrent "last used"
  update writes a stale copy. Custom `IWebApiKeyStore`s should do the same (see its docs).
- **Recovery code hashes use the password pepper** when one is set; codes stored earlier still redeem.
- **Client:** form commands only run when this site answered the form, and `navigate()` refuses
  `javascript:` and `data:` URLs.
- **Setup warnings:** a missing client address or ignored proxy headers (every visitor would share one
  rate-limit bucket) are logged once.

### Added

- **`security.ipRules.refuseUnknownCountry`** (default `false`): with a country allow-list, refuse clients
  whose country cannot be looked up instead of letting them in.

- **Validated JSON binding:** `request.BindJsonAsync<T>(ct)` reads a JSON body within the route's limit and
  validates its DataAnnotations (nested objects, collections, `IValidatableObject`). Failures come back as a
  binding (415 / 413 / 400) with field errors keyed by JSON path (`items[1].name`); return `ToProblem()`.
- **Response compression** (`compression.enabled`, off): Brotli/gzip through ASP.NET Core. Responses that are
  signed in, use a session, set cookies or carry a CSRF token are never compressed (BREACH);
  `WithoutCompression()` / `AllowPersonalCompression()` per route.
- **ETags for pages and JSON** (`cache.eTags` or `WithETag()`, off): weak ETags from the body hash and `304`
  for a matching `If-None-Match`; never on personal responses.
- **Localization** (`localization.enabled`, off): culture per request from query, cookie or `Accept-Language`
  (supported cultures only), `IWebTextResources` with theme JSON files (`theme/locales/{culture}.json`) and a
  fallback chain, `{t:key}` in the request culture, a culture switch endpoint, `Content-Language`, and output
  and fragment caches that vary by culture.
- **Webhook signatures:** `WebWebhookVerifier` checks HMAC-SHA256 signatures (hex/Base64, prefixes, timestamp
  window, several secrets for rotation, GitHub and Stripe presets) in constant time.
- **Pagination:** `WebPagination`, `WebPagedResult<T>` and `WebPageLinks` (clamped pages, links that keep the
  query string); MiniBlog uses them.
- **Sitemap and robots.txt:** `web.AddSitemap(...)` serves `/sitemap.xml` (anonymous parameterless pages plus an
  app `IWebSitemapProvider`, absolute URLs from `PublicBaseUrl`) and `/robots.txt`.
- **Metrics and tracing:** a `CodeLogic.WebLogic` meter and activity source (route requests and duration,
  security and rate-limit rejections, sign-ins, realtime connections, queue lengths; security-phase and
  template spans). Tags are low-cardinality and never hold IPs, user ids or query strings. See
  [Observability](docs/guides/observability.md).
- **Form ↔ entity mapper** (back from 0.x): the injectable `WebFormMapper` (`request.Forms.Mapper`) with
  `[WebFormMapFrom]` / `[WebFormMapIgnore]`; form → entity only writes the form's own fields.
- **Events:** `SecondFactorRequiredEvent`, and `UserSignedInEvent.IsRefresh` for re-sign-ins that are not new
  sign-ins.

### Docs

- New guides: Localization, Observability. The migration guide maps 0.x config keys to 4.9 and lists renamed
  contracts and events.

## 4.9.14-preview (2026-10-30)

### Changed

- **`HttpError` keeps the error body.** `error.data` is the parsed body as it came (JSON or text), so APIs whose
  errors are not ProblemDetails (`{ success: false, error, message }`) no longer lose their text; a string
  `message` field also fills `problem.detail` (and so the error's message) when there is no `detail`. Form posts
  sent through the upload path behave the same.

## 4.9.13-preview (2026-10-30)

### Fixed

- **External sign-ins and account links started from a POST form work.** Browsers apply the page's
  `form-action` to the redirect that follows a form post, so a form posting to a route that calls
  `WebExternalLoginFlow.ChallengeAsync` was blocked under the default `form-action 'self'` (the browser stayed on
  the page). The origins registered providers redirect to are now added to `form-action` on every page.

### Added

- **`IWebExternalLoginProvider.RedirectOrigins`** (default: none): the origins the challenge redirects to. Steam
  answers `https://steamcommunity.com`; OAuth/OIDC providers the origins of `AuthorizationEndpoint` and
  `Authority` (an issuer whose discovered authorization endpoint is on another host needs `AuthorizationEndpoint`
  set, or the host in `headers.formActions`).
- **`headers.externalLoginFormActions`** (default `true`) turns this off.

## 4.9.12-preview (2026-10-30)

### Added

- **Deleting accounts.** `WebAccountService.DeleteAccountAsync(userId, byUserId, ct)` ends the user's sessions,
  removes their passkeys and recovery codes, deletes the user, and ends sessions again afterwards (a request
  running during the delete cannot leave one behind). Apps had to clear each store themselves, keyed by the exact
  `WebUser.Id`; a wrong id format left sessions working until the next security-stamp check. Fails with
  `weblogic.auth.delete_unsupported` or `weblogic.auth.user_not_found`.
- **`IWebUserDeletionStore`**, an optional user-store capability: `DeleteAsync(userId)` removes the user, their
  external-login links and the app's own data for the account. `InMemoryWebUserStore` and `MySqlWebUserStore`
  implement it (MySQL: user and login rows in one transaction).
- **`UserDeletedEvent(UserId, ByUserId)`**: audited as `auth.account` / `deleted` (with `by` for an administrator);
  realtime connections of the user close.

### Changed

- `WebAccountService` takes `IWebPasskeyStore` and `IWebRecoveryCodeStore` in its constructor (both are always
  registered; only code that constructs the service by hand needs to pass them).

## 4.9.11-preview (2026-10-30)

### Fixed

- **Form messages survive plain posts.** `FormResult.Success("Saved.", "/next")` only reached the user when the
  WebLogic client posted the form; a plain post (no `data-wl-form`, or no JavaScript) got the 303 and the message
  was lost. The message now travels to the next page as a one-shot flash and the client shows it as a toast.
- **Plain posts with errors and no fallback template go back to the form.** They used to get a bare 422 text page
  with the summary. When the post came from a page of this site (Referer, same scheme and host) they now get a 303
  back to it and the errors as a `danger` toast; without such a Referer the 422 text answer stays.

### Added

- **`WebFlash`** (DI singleton): `Set(http, message, variant)` before any redirect, `Take(http)` to read and clear.
  The message rides in the HttpOnly cookie `__Host-wl_flash` (no prefix over plain HTTP), protected with
  DataProtection, valid for two minutes and cut to 500 characters; forged or expired cookies are dropped.
  `{weblogic_scripts}` takes it into the client config as `flash: { message, variant }` (`success`, `info`,
  `warning`, `danger`), and the client shows it once at start and after partial navigation (as text, never HTML).
  Requests that carry the cookie skip the output cache so the message is not stuck behind a cached page.

## 4.9.10-preview (2026-10-29)

### Fixed

- **A foreach alias can no longer be a template keyword.** `{foreach:model:tabs as t}` followed by `{t:label}`
  printed the text key "label" (the `{t:…}` text directive wins over the alias) with no error, and an alias named
  `section` opened a section and failed later with an unrelated "Unexpected {empty}". The parser now refuses
  aliases that are directive or scope words (`section`, `rendersection`, `foreach`, `if`, `ifnot`, `elseif`,
  `switch`, `case`, `widgetarea`, `form`, `widget`, `partial`, `asset`, `t`, `raw`, `model`, `page`, `query`,
  `route`, `item`, `param`, `loop`, `user`) with a message naming the alias. ThemeCheck reports it the same way.
  The MiniBlog sample used `as t` and showed "url"/"name" instead of its tags; it now uses `tag`.

## 4.9.9-preview (2026-10-27)

### Added

- **Account changes are audited.** `WebAccountAuditRecorder` writes these to the audit log:
  - registration, password change and reset;
  - e-mail change;
  - two-factor on/off, recovery codes regenerated or used;
  - external logins linked or unlinked;
  - API keys created or revoked;
  - lockouts.
  Changes made during a request carry the request (IP hash, path, trace id); others carry only the user.
  Before, only sign-in/out, passkeys, re-authentication and session revokes were audited, so apps kept
  their own logs for the rest. `AddHttpContextAccessor` is now registered.
- **New events:**
  - `EmailChangedEvent`, raised after a confirmed address change, in addition to `EmailConfirmedEvent`;
  - `RecoveryCodesRegeneratedEvent`, which is not raised for the first codes created when two-factor is
    turned on;
  - `ExternalLoginChangedEvent`.
- **Unlinking external logins:**
  - `WebExternalLoginFlow.UnlinkAsync(user, provider)` fails with
    `weblogic.auth.external_login_not_found` when there is no link;
  - `IWebUserExternalLoginStore.RemoveExternalLoginAsync` is implemented by the in-memory and MySQL
    stores. It is a default interface method, so existing custom stores still compile; they throw
    `NotSupportedException` until they implement it;
  - `LinkAsync` now raises `ExternalLoginChangedEvent`.
- **`<img src>` accepts base64 raster `data:` images** (png, jpeg, gif, webp), for example a two-factor
  QR code from `WebTwoFactorEnrollment.QrCodeDataUri`. SVG data, other `data:` URLs and `data:` in every
  other URL attribute stay blocked. A new encoding context, `TemplateEncodingContext.ImageUrlAttribute`,
  handles this.

### Fixed

- **Partial navigation between layouts.**
  - **Before:** when a theme did not set `data-wl-layout` on its shells, a link to a page with another
    layout swapped that page's shell content into the current layout.
  - **Now:** WebLogic writes the document's outermost template into `wl-config` (`layout`), and the
    client loads the page in full when it differs. A `data-wl-layout` set by the theme still wins.
  - **API:** `ITemplateScriptProvider.GetScriptTags(httpContext, nonce, layout)` (default method) and
    `TemplateRenderContext.DocumentTemplatePath`.
- **Signing the same user in again kept dropping "remember me".** `SignInAsync` took `bool persistent`
  (default `false`), so signing the same user in again turned a persistent session into a browser
  session. It now takes `bool? persistent` (default `null`): null keeps the current choice for the same
  user and means "not persistent" for anyone else. Callers passing `true`/`false` are unchanged; code
  compiled against the old signature must be rebuilt.

### Docs

- `client.md`: requests (`wl.http.post` sends JSON; forms and uploads use `request(url, { method, form })`;
  errors throw `HttpError`) and partial navigation across layouts.
- `templates.md`: `<img src>` data images. The blocked-URL replacement is `about:blank#blocked`, not `#`.
- `security-pipeline.md`: audit categories.
- `external-logins.md`: linking and unlinking.
- `authentication.md`: `persistent: null`.

## 4.9.8-preview (2026-10-27)

### Fixed

- **Form binding matched posted names case-sensitively.** A field named after the property (`Image`,
  `Email`) did not bind from a client posting `image` or `email`: the field stayed empty, so a
  `[Required]` field failed and an optional one was silently ignored. Posted names now match
  case-insensitively, in `BindAsync`, remote field validation, wizard steps and repeater items (file
  fields already did). If a name is posted twice in different case, the values are merged in posted
  order and a single-value field takes the first, instead of the post failing. The internal `__wl_*`
  and CSRF fields are recognised in any case too.

### Changed

- A form model whose fields differ only in case (`Name` and `name`) is refused when it is registered
  (`InvalidOperationException`), because those fields could no longer be told apart.

## 4.9.7-preview (2026-10-27)

### Added

- `WebHtmlSanitizer`: opt-in `style` declarations and embed iframes, for rich text that resizes images or
  embeds videos.
  - `WebHtmlSanitizerOptions.AllowedStyleProperties`: property name → value check. The attribute is
    rebuilt from the allowed declarations only. Values with comments, escapes, quotes, `url()` or any
    function other than `rgb()`/`rgba()`/`hsl()`/`hsla()` are refused before the check, as are
    unknown properties; `!important` is stripped.
  - `WebCssValues`: `Length`, `Percentage`, `Color`, `OneOf(...)`, `Any(...)` value checks.
  - `WebHtmlSanitizerOptions.AllowedFrameSources` (`WebFrameSource(host, pathPrefix)`): https only,
    exact host, default port, no user info. A kept iframe is rebuilt with `src`, `width`, `height`,
    `title`, `loading` and the global attributes, plus `FrameSandbox`, `FrameAllow`, `allowfullscreen`
    and `referrerpolicy="strict-origin-when-cross-origin"`; its fallback content is dropped.
  - Defaults are unchanged: no `style` attributes, no iframes. Add the frame hosts to the CSP
    (`security.headers.frameSources`) as well.

## 4.9.6-preview (2026-10-27)

### Security

- New-device e-mails no longer carry the raw `User-Agent` header. When the browser was not
  recognised, the header (chosen by the client) went into the mail as the `device` value, and a CL.Mail
  HTML template using it could be injected into. Unrecognised browsers are now named "an unknown
  browser".

### Added

- `WebSignInResult.Error`: when `CompletePasswordChangeAsync` refuses the new password, the result keeps
  the token and carries the password policy's message ("Use at least 10 characters.", "The password
  must not contain your user name or e-mail."), so the page can say why.

### Changed

- `UseUserStore<T>()` and the other `Use…<T>()` registrations add `T` as a singleton of its own type and
  resolve the contract to that same instance. Apps can inject their store by type (for app-specific
  methods) without casting `IWebUserStore`, and a class registered for several contracts is one instance.

## 4.9.5-preview (2026-10-26)

### Added

- Step-up with alternatives: `RequireRecentSignInAnyOf(maxAge, ["pwd", "otp"], ["passkey"])` on routes,
  groups and policies accepts any one complete set of methods. `RecentSignInRequirement.Alternatives`
  replaces `Methods`, and `WebRouteSettings.RecentSignInAlternatives` replaces `RecentSignInMethods`.
- `WebUserAgent`: browser and system family of a user agent ("Chrome on Windows"), and
  `WebSessionInfo.Device`.
- `Realtime.SessionCheckSeconds` (30) and `SessionEndedEvent`.

### Fixed

- A revoked session kept its realtime connection. Signing a device out, the per-user session cap and
  password-reset sign-outs ended the session, but its SSE/WebSocket stream stayed open for up to
  `MaxConnectionMinutes` (60) and kept receiving that user's messages. Connections now record their
  session and close when it ends: at once on the same node, and within `SessionCheckSeconds` on others.
- New-device e-mails compared the exact user-agent string, so every browser update was mailed as a new
  sign-in. They now compare browser and system family and name the device ("Chrome on Windows").

### Changed

- CodeLogic.WebLogic.MySql uses only CL.MySQL2's typed API (now CodeLogic.MySQL2 4.9.101): the add-on
  contains no SQL text. Rate limits refill and charge a bucket with one atomic update-and-read, a
  sign-in failure is one upsert, a fresh one-time key is one round trip, and recovery code sets are
  replaced in one transaction.

## 4.9.4-preview (2026-10-26)

### Added

- Passkeys (WebAuthn), verified in-house: CBOR, COSE keys (ES256/384/512, RS256, PS256), authenticator
  data, signatures, and the `none`, `packed` and `fido-u2f` attestation formats.
  - **Three uses:** passwordless sign-in (`request.Auth.PasskeySignInAsync`, multi-factor, so no TOTP
    step), the second factor after a password (`CompleteTwoFactorWithPasskeyAsync`), and step-up
    (`ReauthenticateWithPasskeyAsync`).
  - **Registration and management:** `BeginPasskeyRegistrationAsync` and `CompletePasskeyRegistrationAsync`,
    plus list, rename and delete. Users are e-mailed when a passkey is added or removed.
  - **Safety:** ceremony state is sealed and each challenge is single-use (works across nodes).
    Origin, RP id, user presence and verification, backup flags and the user handle are checked.
    A signature counter that goes backwards refuses the sign-in (`PasskeyCloneSuspectedEvent`).
  - **Lockout:** the password lockout neither blocks passkeys nor counts passkey failures, because
    credential ids are not secret. Failures are throttled instead.
  - **Wiring:** `IWebPasskeyStore` (`web.UsePasskeyStore<T>()`, an in-memory store with
    `UseInMemoryAccounts`) and `Auth.Passkeys` configuration (RP id, origins, timeout, attestation,
    second factor without PIN, maximum per user).
- Client: `WebLogic.passkeys` (`signIn`, `register`, `verify`, passkey autofill) and declarative
  `data-wl-passkey` buttons.
- Testing: `WebTestAuthenticator`, a software authenticator for testing passkey endpoints. The suite
  also runs the client against a headless-Chrome virtual authenticator.
- CodeLogic.WebLogic.MySql: `wl_passkeys` (`WebMySqlStores.Passkeys`, included in `All`), with an
  atomic counter update.
- Starter sample: passkey sign-in with autofill, passkey as the second factor, and a Passkeys card on
  the account page.

### Fixed

- A suspended user's reason and end date were lost on the way back from password, magic-link and
  external sign-in (`WebSignInResult.Suspension` was null), so the suspension page could not show them.

## 4.9.3-preview (2026-10-26)

### Added

- App-managed IP rules and blocklists: `IWebIpRuleProvider` (`web.AddIpRuleProvider<T>()`) returns
  `WebIpRule`s (deny, allow or exempt; network or country; expiry; reason) merged with
  `Security.IpRules`, and `IWebReputationListProvider` returns DNSBL zones that replace the CL.NetUtils
  services. Cached for `IpRules.ProviderCacheSeconds` (60); `IWebSecurityRulesInvalidator.Invalidate()`
  applies edits at once; a failing provider keeps the last good rules. Exempt addresses skip the
  allow-list, country rules and the DNSBL check.
- `WebSecurityRejectedEvent.RuleId` (and `WebSecurityDecision.RuleId`): the matched rule
  (`ban-42`, `config.deny[0]`, `dnsbl:{zone}`) for hit counters, never the client address.
- DataProtection key ring in CL.Storage: `AddDataProtection().PersistKeysToCodeLogicStorage(connectionId, path)`
  (one file per key, never overwritten, storage errors fail instead of minting new keys), and
  `ProtectKeysWithSecret(variable, previousVariables...)` to encrypt keys at rest with AES-256-GCM
  from an environment secret, with rotation. Cluster checks accept the storage repository and warn
  about a plain folder.
- Plugin assets: `b.MapAssets(assembly, "assets/", name)` serves embedded files at
  `/_weblogic/plugins/{name}/...` (ETag, extension allowlist, path checks, removed with the plugin);
  `{asset:name:path}` gives a fingerprinted URL, and a theme file at `assets/plugins/{name}/{path}`
  overrides it.
- Group layouts: `WithLayout("admin/layout")` on routes and groups, used by page templates that
  declare no `{layout:...}` (`TemplateRenderRequest.DefaultLayout`).
- Account suspension: `WebUser.SuspendedUntil` and `SuspensionReason`. Sign-in returns
  `WebSignInStatus.Suspended` with `WebSignInResult.Suspension` (only after the credentials were
  proven); sessions end at the next stamp check and API keys stop working.
  `WebResult.AccountSuspended(suspension)` renders the theme's `errors/suspended` page (plain fallback,
  ProblemDetails for API clients). Both samples handle it; MiniBlog adds two user columns.
- Git theme credentials in `ThemeConfig`: `GitTokenEnvironmentVariable` (or the secret `GitToken`),
  `GitUserName`, `GitSshKeyPath` and `GitSshPassphraseEnvironmentVariable`.
- `WebThemeChecker.Check(folder)` lists templates that do not parse (file, line, column), and
  `tools/CL.WebLogic.ThemeCheck` runs it from the command line. CI checks both sample themes.

- New package **CodeLogic.WebLogic.MySql**: production stores on CL.MySQL2 for every contract
  (users with lockout, e-mail and external logins; sessions with device listing; API keys; recovery
  codes; one-time keys; login throttle; rate limits; audit; widget settings; dashboards) and the
  DataProtection key ring. `web.UseMySqlStores(connectionId, o => o.Stores = ...)`,
  `AddDataProtection().PersistKeysToMySql(connectionId)`. Schema sync at startup, a background sweep,
  and cross-node guarantees (single-use consumes, atomic lockout, exact rate-limit capacity, versioned
  dashboards). Tested against MySQL 8.4 in CI.
- New package **CodeLogic.WebLogic.ExternalLogins**: `AddSteamLogin()` (moved from the starter
  sample), `AddOAuthLogin(options)` for any OAuth 2.0 / OpenID Connect provider (authorization code +
  PKCE S256, nonce, discovery with issuer check, in-house JWT validation for RS/PS/ES 256-512 with
  JWKS rotation, `iss`/`aud`/`azp`/`exp`/`nbf`/`iat`, RFC 9207 `iss` check), and presets
  `AddGoogleLogin`, `AddMicrosoftLogin`, `AddGitHubLogin`, `AddDiscordLogin`.
- `WebExternalChallenge.CodeVerifier` and `CodeChallenge`: `WebExternalLoginFlow` now creates a PKCE
  verifier per sign-in and keeps it in its protected cookie.

### Changed

- Releases are manual only: the `promote.yml` workflow that merged `main` into `release` after green
  tests is removed. Publish with `git push origin main:prerelease` or `main:release`.
- `IpRulesStage` and `ReputationStage` take a `WebSecurityRules` (resolved from DI).
- MiniBlog uses `CodeLogic.WebLogic.MySql` for its stores and key ring (encrypted when
  `MINIBLOG_KEYRING_SECRET` is set); its own user, session, recovery-code, widget and dashboard
  stores are gone. The starter sample uses `CodeLogic.WebLogic.ExternalLogins` (Steam, plus Google,
  Microsoft, GitHub and Discord when `STARTER_{PROVIDER}_CLIENT_ID` and `_CLIENT_SECRET` are set).

## 4.9.2-preview (2026-10-26)

### Added

- `request.Auth.SignInExternalAsync(user, provider)`: sign-in for users an external provider vouched
  for. Applies the account rules (disabled, locked, other tenant) and asks users with two-factor
  authentication for their code, like a password sign-in. Recorded as `ext:{provider}`.
- Per-area sign-in pages: `WithLoginPath(path)` and `WithAccessDeniedPath(path)` on routes and
  groups (inherited; local paths only). Signed-in users without access are sent to the denied page
  instead of a 403 (pages only).
- Step-up: `RequireRecentSignIn(maxAge, methods...)` on routes and groups, and on policies
  (`RecentSignInRequirement`). Failing it asks the user to sign in again (`reauth=1` redirect, or
  `401` with `error="reauthentication_required"` for APIs) instead of forbidding.
  `request.Auth.ReauthenticateAsync(password, code)` proves the user again; sessions and
  `WebIdentity` record `AuthenticatedAt`.
- "Remember me": a `persistent` flag on every sign-in method, carried through the second factor
  and a required password change. `Session.PersistentIdleTimeoutDays` (30) and
  `Session.PersistentAbsoluteTimeoutDays` (90).
- Sessions as devices: records keep the user agent, authentication time and "remember me"; the
  optional store capability `IWebSessionListStore` enables `request.Auth.ListSessionsAsync()`,
  `RevokeSessionAsync(idHash)`, `Session.MaxPerUser` and new-device e-mails
  (`Auth.Notifications.NotifyNewDevice`, notification kind `NewDeviceSignIn`). The in-memory store
  and both samples implement it; the starter's account page lists signed-in devices.
- CSP: `MediaSources`, `WorkerSources`, `ManifestSources`, `FormActions` and `CspReportTo`
  (`Reporting-Endpoints` + `report-to`). Per-route additions with `WithCsp(c => c.AddFrameSource(...))`
  (validated: hosts, schemes and `'self'` only), built once per route.
- The explorer shows a route's login path, step-up requirement and CSP additions.
- `CodeLogic.WebLogic.Testing` ships a package readme (usage example and helper overview); the
  `CodeLogic.WebLogic` readme gains a quick start and links to the docs.

### Changed (breaking)

- `request.Auth.PasswordSignInAsync`, `SignInAsync` and `SignInWithMagicLinkAsync` take
  `persistent` before the cancellation token: callers passing the token positionally must name it
  (`cancellationToken: ct`). The matching `WebAuthService` methods changed the same way.
- Sessions signed in without "remember me" now use a browser-session cookie (no `Expires`); before,
  every session cookie lasted until the absolute timeout.
- Magic-link sign-in refuses users of another tenant, like password sign-in.
- `WebAuthService` takes a `WebSessionDevices` (resolved from DI).

### Fixed

- CI: golden template snapshots are found under deterministic (`/_/`) build paths, the Markdown
  pathological-input test compares scaling instead of wall-clock time, and parallel Docker builds
  lock the shared NuGet cache.

## 4.9.1-preview (2026-10-25)

First preview of the rebuild on nuget.org.

### Added

- New repository: CL.WebLogic rebuilt from the ground up on CodeLogic 4.9 and published as
  `CodeLogic.WebLogic`. Breaking with the 0.x line — see `docs/guides/migrating.md`.
- `WebLogicLibrary` implements `IConfigReloadable`: `weblogic` config changes are applied live
  through `WebLogicConfigHolder`; restart-only fields are flagged (`WebLogicRestartRequiredEvent`,
  Degraded health) instead of failing the change.
- `IWebLogicContext` decouples toolkit services from the static CodeLogic runtime.
- `CodeLogic.WebLogic.Testing` package with `FakeWebLogicContext` and `RecordingLogger`.
- Hosting: `AddCodeLogicWebLogic()` / `UseCodeLogicWebLogic()` / `MapCodeLogicWebLogic()`. Every
  WebLogic route is a real ASP.NET endpoint (templates and constraints such as `{id:int}`, 405 with
  `Allow`, HEAD for GET routes, per-endpoint CORS) and mixes freely with minimal APIs.
- Routing: `IWebContributor.ContributeAsync(WebContributionBuilder, ct)` with `MapPage`, `MapApi`,
  `MapFragment`, `MapSse`, `MapFallback` and nested `MapGroup` prefixes whose options (anonymous
  access, groups, permissions, policies, CORS, rate limit, body limit, middleware) are inherited.
  Routes are **secure by default**; anonymous routes are listed at registration.
- Contributions are all-or-nothing and removable: `WebContributionHandle`, `OnRemove` cleanups,
  ambiguity detection, a single fallback. CodeLogic plugins implementing `IWebContributor` are
  registered on load and removed on unload.
- Results: `Html`, `Text`, `Json` (per-contributor serializer options), `Bytes`, local-only
  `Redirect` / explicit `ExternalRedirect`, `File` (ranges, ETag), `Problem` / `ValidationProblem`
  (RFC 7807), `NoContent`, `Status`, `Commands` (allowlisted client commands), `Sse`, `FromAspNet`.
- `WebRequestContext` per request (no static accessor) with bounded body readers (413 above the
  route limit), typed route values and cancellation on client disconnect.
- Exception boundary: correlation ids, safe 500 pages (details only in Development), ProblemDetails
  for APIs, bodies for empty 4xx/5xx responses, client disconnects logged at Debug.
- Health probes `/_weblogic/health/live` and `/_weblogic/health/ready`.
- Theme assets served only from the theme's `assets` folder with path containment, dotfile and
  symlink refusal, an extension allowlist, ETag / Last-Modified and immutable caching for `?v=` URLs.
- Templates: the AST template engine, ported and split into small types. Two engines share one set
  of execution semantics (`TemplateOps`): `ClosureTemplateCompiler` (default; compiles a template
  once into delegates) and `TemplateInterpreter` (the reference AST walk), selected with
  `Theme.TemplateEngine`. The legacy regex engine is gone.
- Context-aware output encoding: the parser infers whether each value lands in element text, a
  quoted attribute, a URL attribute (scheme allowlist: http, https, mailto, tel), a `style`
  attribute, `<script>` or `<style>`. Unsafe positions (inside a tag, unquoted attributes, `on*`
  handlers, script values without `|json`/`|js`) are template **parse errors**. New filters
  `|json`, `|js`, `|attr`, `|css`, `|url`, `|markdown`, `|sanitize`, `|join`; `|nl2br` now encodes
  first. `WebHtml` marks trusted markup.
- CSP nonces: `{nonce}`, and static `<script>` / `<style>` tags get a per-request nonce
  automatically. New directives `{asset:path}` (fingerprinted, immutable-cacheable URLs),
  `{t:key}` (`IWebTextLocalizer`), `{weblogic_scripts}`; `{foreach}` gains `{empty}`; `{item}` /
  `{alias}` write the current item.
- v1 theme syntax keeps working: `{{key}}` / `{{page.x}}` / `{{item.x}}` tokens (now encoded for
  their context), `{if:accessgroup:…}`, `|uppercase` / `|lowercase`, `a→b` replacements; unknown
  filters still pass the value through.
- Layouts nest, sections defined closer to the page win, partials take parameters, and recursion /
  depth (32) are guarded. `WebResult.Page(...)` and `WebResult.Fragment(...)` (no layout,
  `X-WebLogic-Fragment`).
- `{renderhead}` from `WebPageMeta`: title, description, robots, keywords, canonical, hreflang
  alternates, Open Graph (incl. article times, image alt), Twitter cards and safely serialized
  JSON-LD.
- Theme templates load from the active theme with containment and link refusal; cached compiled
  templates revalidate by timestamp, then source hash, at most every
  `Theme.TemplateChangeCheckSeconds`.
- Themed error pages: `errors/{status}.html`, then `errors/error.html`, falling back to the
  built-in page; API / JSON clients still get ProblemDetails.
- Theme sources: Local, **Git** (CL.GitHelper; clone + fast-forward into `{data}/themes/{id}`) and
  **Storage** (CL.Storage; atomic directory download). `ThemeSyncService.RefreshAsync()` re-syncs on
  demand; a failed update keeps serving the last good copy. `ThemeSyncedEvent`.
- Content: our own `WebMarkdownRenderer` (CommonMark + GFM subset: headings, emphasis,
  strikethrough, code, fenced/indented code, quotes, nested lists, tables, links, images,
  autolinks; raw HTML is written as text; URLs scheme-checked) and `WebHtmlSanitizer` (allowlist,
  re-serialized from our own `HtmlTokenizer`, always balanced, `rel` on links), both covered by XSS
  corpora.
- Template hooks for later milestones are DI contracts with safe defaults: `ITemplateCsrfProvider`,
  `ITemplateWidgetRenderer`, `ITemplateScriptProvider`, `ITemplateAuthorizer`,
  `ITemplateGlobalsProvider`, `ITemplateFilter` (`web.AddTemplateFilter<T>()`).
- Testing: `TemplateTestRenderer` / `InMemoryTemplateLoader` render templates in unit tests
  without a host; golden snapshots run on both engines.

- Security pipeline: ordered `IWebSecurityStage`s in two phases (pre-routing and endpoint),
  registered through DI, validated at startup (unique names, required order and phase) and
  switchable by name (`Security.DisabledStages`, logged). Rejections are audited and published as
  `WebSecurityRejectedEvent` (no client addresses).
- Stages: forwarded headers (off by default, explicit proxies / CIDRs only, hop limit, safe
  `X-Forwarded-Prefix`), host filter and canonical-host redirect, HTTPS redirect to the
  `PublicBaseUrl` host (never the Host header), tenant (`IWebTenantResolver`), IP and country rules
  (CL.NetUtils GeoIP, cached), DNSBL reputation (CL.NetUtils; blocking with a time budget or
  background), global and per-route token-bucket rate limiting (`429` with `Retry-After` and
  `RateLimit-*`; unknown policies fail closed), authentication, request limits (`413`, form field
  limits), authorization and CSRF.
- Response hardening applied when the response starts: nonce-based CSP with `'strict-dynamic'`
  (configurable sources, report-only), HSTS on HTTPS, nosniff, frame protection, Referrer-,
  Permissions-, COOP and CORP policies, `no-store` for signed-in users and CSRF-bearing responses.
  Handlers cannot weaken them except through `request.Security.OverrideHeader` (logged).
- Sessions: one lazy session per request (nothing stored, no cookie until written), `__Host-`
  cookie over HTTPS, token stored only as a SHA-256 hash, idle and absolute timeouts, optional IP
  binding, rotation on sign-in / sign-out / privilege change, sign out everywhere, a sweeper, and
  the `IWebSessionStore` contract (`web.UseSessionStore<T>()`).
- Identity: `WebIdentity` (scheme, ambient flag, groups, permissions, scopes, tenant, amr),
  `IWebAuthenticationHandler` chain (session cookie built in; API keys / bearer / trusted header
  come with the auth milestone), `WebLogic` ASP.NET scheme so `RequireAuthorization()` works on
  minimal APIs.
- Authorization: routes are secure by default; groups, permissions (wildcards, resolved lazily
  through `IWebPermissionResolver`), named policies (`web.AddAuthorizationPolicy`), custom and
  resource-based requirements, `IWebAuthorizationService` for handler code. Pages redirect to
  `Security.LoginPath` with a safe `returnUrl`; APIs get `401` + `WWW-Authenticate`; unknown
  policies deny.
- CSRF v2: session-bound synchronizer tokens (DataProtection-protected pre-session cookie before
  sign-in), masked per render, enforced for every unsafe request to WebLogic routes including
  anonymous ones and the fallback, plus `Sec-Fetch-Site` and `Origin`/`Referer` checks; tokens
  rotate on sign-in / sign-out; `GET /_weblogic/csrf` for SPAs; `{csrf}` in templates.
- Audit: bounded background queue to an app-supplied `IWebAuditSink`; client IPs are HMAC hashed.
- `DevelopmentStoreGuard` refuses to start outside Development with in-memory security stores
  unless `Security.AllowDevelopmentStores` is set.
- `request.Identity`, `request.Session`, `request.Security`; `WebUrl.SafeReturnUrl`.
- Testing: `ManualTimeProvider`; the test host allows development stores by default.

- Auth flows (`Auth/`): `request.Auth` with password sign-in, TOTP and recovery-code second
  factor, magic links, required password change, sign-out (everywhere), refresh and password
  change; `WebSignInStatus` results that never reveal whether an account exists.
- Users: `WebUser` + `IWebUserStore` with optional lockout, e-mail and external-login
  capabilities; null default store, `web.UseUserStore<T>()`, `web.UseInMemoryAccounts()` for
  development.
- Passwords: own PBKDF2-SHA256 hasher (`$wl$pbkdf2-sha256$v=1$i=…`, 600k iterations, optional
  pepper, automatic rehash, pluggable legacy algorithms), NIST-style `WebPasswordPolicy`,
  per-login exponential back-off and per-IP cap (`IWebLoginThrottle`), account lockout.
- Two-factor: enrollment with QR code via CL.TwoFactorAuth, secrets stored DataProtection-
  protected, every time step accepted once, hashed single-use recovery codes
  (`IWebRecoveryCodeStore`).
- Account lifecycle (`WebAccountService`): registration, e-mail verification, password reset,
  e-mail change (confirmed at the new address, old address told), magic links. Tokens are
  DataProtection-protected, purpose-bound, time-limited, bound to the security stamp and
  single-use (`IWebSecurityTokenService`, `IWebOneTimeUseStore`).
- Security stamps: credential changes end other sessions (checked every
  `Auth.SecurityStampCheckMinutes` through the new `IWebSessionValidator` hook); password resets
  end all sessions at once.
- Notifications: background `WebNotificationDispatcher`; `MailSecurityNotifier` (CL.Mail
  templates `weblogic.{kind}` with built-in fallback texts), development outbox writing `.eml`
  files, null notifier by default.
- API authentication: API keys `wl_{prefix}_{secret}` (SHA-256 at rest, constant-time check,
  scopes, groups, tenant, expiry, revocation, allowed networks, per-key rate policy) via
  `X-Api-Key` / `Authorization`; app-validated bearer tokens (`web.AddBearerTokens<T>()`);
  trusted proxy headers (trusted peer + shared secret only); ASP.NET schemes such as Negotiate
  (`web.AddAspNetAuthenticationScheme`).
- External login: `IWebExternalLoginProvider` + `WebExternalLoginFlow` (protected state/nonce
  cookie, safe return URL, account linking).
- Tenancy: `web.UseHostTenants(map)`; users, sessions and API keys of another tenant are
  rejected.
- Events: `UserSignedInEvent`, `UserSignedOutEvent`, `SignInFailedEvent`, `UserLockedOutEvent`,
  `UserRegisteredEvent`, `PasswordChangedEvent`, `EmailConfirmedEvent`, `TwoFactorChangedEvent`,
  `RecoveryCodeRedeemedEvent`, `ApiKeyChangedEvent`.
- `DevelopmentStoreGuard` now also covers the account stores and the outbox.

- Client runtime v2 (`Client/src`, vanilla ES2022, no npm dependencies, CSP-safe): config from
  `#wl-config`, event bus, `http` (same-origin-only CSRF header with lazy token fetch and one
  retry after rotation, keyed cancellation, timeouts, ProblemDetails → `HttpError`), safe `dom`
  helpers, page `modules` (mount/unmount), allowlisted `commands`, ajax `forms` (schema-driven
  client validation, double-submit guard, XHR upload progress, form results), `widgets`
  (`data-wl-action` / `data-wl-refresh`), `realtime` (SSE or WebSocket, back-off with jitter,
  last-event-id resume), partial `navigation` for `[data-wl-shell]` pages (head/title swap,
  history, focus and announcements, full-load fallback), and a pluggable `ui` with `plain` and
  `bootstrap5` adapters. `Client/weblogic.d.ts` ships in the package.
- Our own bundler (`tools/CL.WebLogic.ClientBundler`): exact JS lexer (strings, templates,
  regex vs division, comments), strict module subset, dependency-ordered linking into ESM and
  classic bundles, comment stripping, Brotli/gzip, content hashes and SRI. Runs incrementally
  from MSBuild; output is embedded in `CL.WebLogic.dll`.
- Serving: `/_weblogic/client/{name}.{hash}.{ext}` (immutable, precompressed, ETag/304);
  `{weblogic_scripts}` writes the config block, stylesheet and scripts with SRI and the CSP
  nonce (no CSRF token, so pages stay cacheable). New `Client` config section (adapter, format,
  navigation, stylesheet, test page).
- Head meta written by `WebPageHeadRenderer` is marked `data-wl-head` so navigation can swap it.
- Tests: bundler unit tests, `node --test` suites for the DOM-free modules, and a browser suite
  at `/_weblogic/tests` (Development) that the integration tests run in headless Chrome. CI gains
  a client job; the release pre-flight checks the client is embedded and the bundler is not a
  dependency.
- Forms v2 (`Forms/`): definitions from DataAnnotations (`Required`, `StringLength`, `Range`,
  `RegularExpression` with a 1 s timeout, `EmailAddress`, `Url`, `Phone`, `Compare`, `DataType`,
  any other `ValidationAttribute`, `IValidatableObject`) plus `[WebForm]`, `[WebField]`,
  `[WebOptions]`, `[WebShowWhen]`, `[WebFile]`, `[WebRepeater]`, `[WebStep]` and `[WebIgnore]`;
  fluent `IWebFormConfigurator<T>`; definitions cached per type in a `ConditionalWeakTable`.
- `request.Forms.BindAsync<T>()`: binds only defined fields (no over-posting), invariant browser
  formats, real checkboxes, multi-value fields, indexed repeaters (`Lines[0].Product`), hidden
  conditional fields skipped, rich text sanitized, fixed and provider choices checked, async
  cross-field `IWebFormValidator<T>`s. Messages go through `IWebTextLocalizer` (`forms.*` keys).
- `FormResult`: the client's JSON result (`ok`, `formId`, `errors`, `summary`, `message`,
  `redirect`, `commands`, `data`, `step`; 422 for errors); plain posts get a 303 on success and the
  fallback page re-rendered with values and errors.
- Rendering: `IWebFormRenderer` with `bootstrap5` (default) and `plain` renderers, native
  validation attributes, ARIA (`aria-invalid`, `aria-describedby`, alert summary), the client
  schema block, CSRF, honeypot and timestamp fields; theme overrides per field type
  (`forms/fields/{type}.html`). `{form:id action=… class=… submit=… renderer=…}` template
  directive (both engines); `request.Forms.Prefill(model)` / `RenderAsync<T>()`.
- Anti-bot without third parties: honeypot plus a protected render timestamp (minimum and maximum
  age); `FormBotRejectedEvent`, `FormSubmittedEvent`.
- Multi-step forms: progress in a DataProtection-protected token (stateless, cluster-safe);
  earlier steps can't be altered by later posts; Back button; works without script.
- Uploads: count and size limits, extension allowlist, content sniffing that must match the
  extension, our own `ImageHeaderReader` (PNG, JPEG, GIF, WebP, BMP dimensions), cleaned display
  names; `IWebUploadSink` with a CL.Storage-backed default that stores under random names.
- Endpoints, always registered: remote field validation
  (`POST /_weblogic/forms/{form}/validate/{field}`, CSRF) and options/search
  (`GET /_weblogic/forms/options/{provider}`, anonymous or policy per provider), rate limited
  by `Forms.EndpointRatePolicy`. `WebFormHttpLookupProvider` takes an absolute https URL template
  fixed in code and calls only hosts in `Forms.AllowedLookupHosts` (the old Host-header SSRF is
  gone), with no redirects, timeouts, size caps and a bounded cache.
- Client: `formextras.js` adds show-when toggling (hidden fields are disabled and not validated),
  repeaters from `<template>`, an accessible autocomplete listbox and remote validation; schema
  messages override the defaults; `formnovalidate` submitters skip client validation.
- Builder: `AddForm<T>()`, `ConfigureForm<T, TConfigurator>()`, `AddFormValidator<T, TValidator>()`,
  `AddFormOptions(…)`, `AddFormRenderer<T>()`, `UseUploadSink<T>()`. New `Forms` config section.
- Widgets (`Widgets/`): `b.MapWidget(name, handler, o => …)` from contributors and plugins (removed
  with the contribution), template or trusted-HTML results, actions, instance settings through the
  app's `IWebWidgetSettingsStore`, access rules per widget (signed-in by default), client refresh
  intervals. `{widget:name attr="…"}` and `{widgetarea:name}` render through `WebWidgetRenderer`;
  placements (`b.PlaceWidget(area, widget, …)`) are ordered, filtered by path globs and access; a
  failing widget is logged and replaced by a comment. Endpoints are always registered:
  `GET /_weblogic/widgets/{name}` (fragment) and `POST /_weblogic/widgets/{name}/actions/{action}`
  (CSRF, 64 KB JSON).
- Contributions can stage non-route registrations with `OnCommit`; a contribution that fails while
  committing is rolled back completely.
- Dashboards (`Dashboard/`): layout models and pure helpers (`WebDashboardLayouts`: keys, normalize,
  move, add, remove), app-supplied `IWebDashboardLayoutStore` with optimistic versions,
  `IWebDashboardOwnerResolver` (default: the signed-in user, per tenant) and
  `IWebDashboardDefaults`. `GET/PUT /_weblogic/dashboard/{key}` (JSON, or rendered with
  `?format=html`). The owner always comes from the server — the old `ownerKey` query parameter and
  `..` keys are gone. Client `dashboard.js`: edit mode, drag and drop, Alt+Arrow moves, add/remove,
  conflict reload.
- Realtime (`Realtime/`), replacing SignalR: `WebRealtimeHub` with audiences (Public, Authenticated,
  Group, Permission, User, Tenant, Internal) and channels, server-sent events
  (`/_weblogic/realtime/sse`) and WebSockets (`/_weblogic/realtime/ws`, Origin-checked, ping/pong,
  optional `IWebRealtimeReceiver`), Last-Event-ID replay filtered by audience (a lost resume point
  sends `weblogic.replay-gap`), bounded per-connection queues, connection limits per node and per
  client, a maximum connection lifetime, connection tickets for cookieless clients
  (`POST /_weblogic/realtime/ticket`), `IWebRealtimeBackplane` (in-process default), event bridges
  (`web.BridgeEvent<T>(…)`, `b.BridgeEvent<T>(…)`) with explicit data mapping, connections closed on
  sign-out and password change, config change notices (property names only) to operators.
  `Realtime.BroadcastRequests` is off by default and never includes IPs or query strings.
- Caching (`Caching/`): routes opt into the shared-framework output cache with
  `.WithOutputCache(policy)`; WebLogic's policy runs first (anonymous GET/HEAD without credentials;
  nothing stored with cookies, issued CSRF tokens, session writes, non-200 or private responses;
  varies by host, tenant and client type) and the cache sits after endpoint security.
  `web.AddOutputCachePolicy(name, …)`, fragment cache `request.Cache.GetOrAddAsync(…)` (tenant-scoped
  keys, tags, single-flight factories, bounded), `IWebCacheInvalidator.EvictTagsAsync` for both.
- Explorer: `/_weblogic/explorer` and `/_weblogic/explorer.json` list routes with their protection,
  the anonymous routes, the security pipeline, widgets and areas, forms, options providers,
  realtime and contributors. On in Development; elsewhere only with `Explorer.InProduction` and the
  `weblogic.explorer` permission. The page is static, nonced and builds everything as text.
- New config sections `Realtime`, `Cache`, `Explorer`; the client config carries the realtime
  settings (`Realtime.ClientTransport`, `Realtime.ClientAutoConnect`).
- Development stores for widget settings and dashboards log a warning outside Development.
- Samples (`samples/`), rebuilt on the v2 toolkit and runnable as a deployable Docker demo
  (`samples/docker`: compose with MySQL 8.4, Mailpit and an optional Caddy HTTPS proxy):
  - `StarterWebsite`: every toolkit area in use, with app-owned JSON-file stores for users,
    sessions, API keys, recovery codes, dashboards and widget settings. It covers registration
    with e-mail verification, password reset, TOTP with recovery codes, personal API keys for
    `/api/v1`, Steam OpenID sign-in, the forms gallery and wizard, dashboards, the live wall
    (SSE), and output and fragment caching.
  - `MiniBlog`, `MiniBlog.Data` and `Plugins/MiniBlog.Admin.Plugin`: a blog on CL.MySQL2 with
    MySQL stores, cached pages tagged `posts`, RSS and sitemap, posts and the editor account
    seeded once, and the admin area as a CodeLogic plugin.
  - The Docker images pack the toolkit and publish the samples against the package. They run in
    Production as a non-root user with a read-only root filesystem and keep all state in `/data`.
  - `samples/docker/smoke.py` is an end-to-end test over HTTP. A new CI job (`samples`) builds
    the images, runs the stack, and runs the smoke tests before and after a restart.
  - The samples are in the solution, so CI compiles them with warnings as errors.
- Contributors and plugins can register forms and options providers: `b.MapForm<T>()` and
  `b.MapFormOptions(provider)`. They are removed with the contribution, and a name that is
  already registered fails the contribution.
- `WebDashboardErrors`: the error codes app stores return (`Conflict()` → 409, `Full()` → 503).

- Plugins can ship templates: `b.MapTemplates(assembly, "theme/")` registers embedded `.html`
  resources (`b.MapTemplate(path, source)` for one), removed with the contribution. A theme file with
  the same path wins, so sites can restyle plugin pages. The MiniBlog admin plugin ships its own
  templates this way.
- Cluster mode (`Cluster.Enabled`): startup fails while state that must be shared (sessions,
  accounts, API keys, recovery codes, one-time tokens, login throttle, rate limits, realtime
  backplane, notifier) is per node or the DataProtection key ring is not shared; warns for widget
  settings, dashboards, fragment and output caches and a missing application name.
  `Cluster.AllowNodeLocal` accepts deliberate exceptions (logged). Per-node stores implement the
  marker `IWebNodeLocalStore`.
- `WebRealtimeHub.PublishToTenantAsync(tenantId, …)`; envelopes carry an optional `TenantId` and
  are only delivered to connections of that tenant.
- `RateLimits.Ipv6PrefixLength` (default 64): IPv6 clients are limited per prefix and IPv4-mapped
  addresses count as IPv4, in the rate limits and the login throttle.
- `tools/CL.WebLogic.LoadTest`: a dependency-free HTTP load generator (requests/s, p50/p95/p99,
  status codes; `--header` for cookies).
- Documentation site (`docs/`, DocFX, `docs.yml` publishes to GitHub Pages): getting started, 16
  guides and 9 scenario guides (marketing site, CMS, admin, multi-tenant SaaS, SPA/mobile API,
  intranet, Steam community, plugin platform, cluster), plus the security model with its documented
  limits.

### Changed (breaking)

- `IWebWidgetSettingsStore` is keyed by owner and instance: `GetAsync(ownerKey, instanceId, ct)`,
  and `WebWidgetSettings` gains `OwnerKey`. The owner comes from `IWebDashboardOwnerResolver`
  (dashboard key `widgets`), never from the request. `WebWidgetContext.SaveSettingsAsync` returns
  `false` when there is no owner (anonymous visitors).
- Remote field validation (`/_weblogic/forms/{form}/validate/{field}`) only answers for fields with
  `[WebField(Remote = true)]` (404 otherwise) and applies the options provider's access rules.
- Templates: `|js` is only accepted inside a quoted JavaScript string; elsewhere in `<script>` it is
  a parse error (use `|json`). A value right after `<` or `</` and the `srcdoc` attribute are
  rejected like event handlers.
- The external-login state cookie is `__Host-wl_ext`.
- Cookies are `Secure` and `__Host-`-prefixed, and HSTS is sent, outside Development whenever
  `PublicBaseUrl` is `https`, even if the request arrived over HTTP from an untrusted TLS proxy.
- A wrong password on a locked account now returns `InvalidCredentials`; the lock is only revealed
  together with the correct password.

### Security

Fixes from the pre-release security review (each with a regression test):

- Sign-out fully resets the session (values, CSRF secret, identity) and rotates its id; re-signing
  the same user keeps the absolute timeout. `RefreshAsync` after a security-stamp change deletes the
  user's other sessions.
- One password attempt per login and one second-factor attempt per user run at a time on a node
  (`WebAttemptGate`), so parallel bursts cannot outrun the throttle.
- Widget endpoints enforce placement access rules; widget settings can no longer be read or written
  across owners by guessing instance ids.
- Markdown inline parsing is bounded (no quadratic scans on crafted input).
- Realtime tenant isolation (see `PublishToTenantAsync`).
- The in-memory rate-limit store evicts by each bucket's own refill rate, fullest first, so a flood
  of new addresses cannot reset drained buckets; IPv6 clients cannot rotate addresses inside a /64.
- `ForwardedHeadersStage` parses `X-Forwarded-For` values that carry a port.
- API keys stop working when their owner is disabled or deleted (`api-key-owner`).
- Magic-link sign-in on a never-confirmed address drops a password set at registration, rotates the
  stamp and ends other sessions (account pre-hijacking); it also honours `RequiresPasswordChange`.
- Password reset, magic-link, verification and e-mail-change mails are limited to 3 per address and
  kind per 15 minutes; alerts are never limited.
- The output cache neither serves nor stores responses for requests carrying a session cookie, or
  when the session was loaded.
- Path exclude patterns fail closed when their regex times out.
- `DisabledStages` is fixed at startup; a config reload cannot switch stages off.
- Client: inert script types are allowlisted when swapping HTML, upload CSRF headers go to the same
  origin only, and dashboard URLs must be local.
- Outside Development a warning is logged when DataProtection keys are not persisted.

### Performance

- Theme assets: resolutions (including misses) are cached for 2 seconds and files up to 256 KB are
  served from memory (about 8x the throughput for small assets).
- The template loader caches whether optional templates exist (field overrides, themed error
  pages), so forms and 404 pages no longer touch the file system on every render.

### Fixed

- Kestrel's `Server: Kestrel` header is no longer sent (`AddServerHeader = false`), and
  `X-Powered-By` is removed.
- Default dashboard items get stable instance ids (derived from the owner, key, position and
  widget). Before, every render made new ones, so widget settings saved before the first layout
  save never matched an item.
- `dotnet pack src/CL.WebLogic` on a clean checkout: the client bundler now runs after the
  project references are built (it ran at `BeforeBuild` and found no bundler).

### Removed

- The build-time template source generator (`CL.WebLogic.TemplateCompiler`) is not part of 4.9:
  the closure compiler already compiles each template once into delegates, and the generator would
  need `Microsoft.CodeAnalysis` at build time, against the no-third-party-packages rule.
