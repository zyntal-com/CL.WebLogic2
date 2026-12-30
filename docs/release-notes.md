# Release notes

Every package published from this repository, newest first, since WebLogic 5.0. The
[CHANGELOG](https://github.com/zyntal-com/CL.WebLogic2/blob/main/CHANGELOG.md) has the full details. Each release
has its own entry here: adding one is part of every push to `prerelease` or `release`.

<div class="rn-legend">
<span class="badge rounded-pill text-bg-success">Stable</span>
<span class="badge rounded-pill text-bg-warning">Preview</span>
<span class="badge rounded-pill text-bg-danger">Security</span>
<span class="badge rounded-pill text-bg-dark">Breaking</span>
<span class="badge rounded-pill text-bg-info">Dependencies</span>
</div>

Sections in each release: ✨ **What's new** · 🔧 **Changed** · 🐛 **Fixed** · 🔒 **Security** · ⚠️ **Breaking** ·
🗑️ **Removed** · 📦 **Dependencies**. A release only lists the sections it has.

---

## 5.2.39-preview

<div class="rn-meta">
<span class="badge rounded-pill text-bg-warning">Preview</span>
<span class="badge rounded-pill text-bg-dark">Breaking</span>
<span class="rn-date">30 December 2026 · <code>weblogic-preview-v39</code></span>
</div>

Changes since the 5.2.38 preview below. The `samples/Showcase` site now carries WebLogic.UIKit 0.3.3.

### ✨ What's new

- **Maintenance mode:** close the site with a config setting or from code, without a restart. Visitors get your error
  page with `503` and `Retry-After`; health checks and the people you name get through. See
  [Maintenance mode](guides/maintenance.md).
- **Connected apps:** list and disconnect the apps a user let in, and list and unlink external logins without locking
  the user out. A user store of your own needs `ListExternalLoginsAsync` for the latter. See
  [Connected apps](guides/connected-apps.md).
- **Server side of the kit's controls:** check loose uploads and signatures, work out a new drag order, and read and
  push messages. See [Server side of the kit's controls](guides/kit-controls.md).
- The Showcase sample has sign-in with passkeys, two-factor and a practice provider, a Connected apps page and a Desk
  page.
- The identity guides say what is tested, that the OpenID conformance suite has not been run, and the known gaps.

### ⚠️ Breaking

- `maintenance` is now the name of a built-in security stage. If you registered a stage of your own with that name,
  rename it, or the site does not start.

---

## 5.2.38-preview

<div class="rn-meta">
<span class="badge rounded-pill text-bg-warning">Preview</span>
<span class="badge rounded-pill text-bg-dark">Breaking</span>
<span class="rn-date">29 December 2026 · <code>weblogic-preview-v38</code></span>
</div>

Changes since the 5.2.37 preview below. The `samples/Showcase` site now carries WebLogic.UIKit 0.3.2.
**Coming from 5.2.37, read the Breaking section first** and run the theme check tool on your theme.

### ✨ What's new

- **Server-side data grids:** `WebGridRules` and `WebGridRequest` read page, size, sort, group, search and column
  filters against an allow-list, and `WebGridColumns<T>` applies them to a LINQ query or a list. See
  [Server-side data grids](guides/data-grids.md).
- **Booking times:** `web.AddBookings()` lets a visitor hold a time for a short while and book it, with clashes refused
  and limits per visitor.
- **Sign in again:** the client event `auth:reauthenticate`, and the opt-in `client.redirectOnReauthentication`.
- **`data-wl-filter`** on a GET form navigates on submit and select change.
- `security.audit.recordAllRequests` now records requests (before, the setting did nothing).
- Themed error pages get the Retry-After seconds as `{model:wait}`.

### 🔧 Changed

- The templates guide covers partial arguments, loop items in partials, closing tags and common mistakes. Closing-tag
  errors name the opening tag, its line and the expected closer.
- Texts of rendered forms (`forms.*`) and client failure messages (`client.*`) can be localized.
- A Color form field is checked on the server and accepts only `#rrggbb`.
- `.vtt` is in the default `theme.allowedAssetExtensions`; a saved configuration keeps its own list.
- The in-memory widget and dashboard stores warn on their first save instead of at every start.
- `WebLogic.bus.emit` returns false when a handler called `preventDefault()`; `WebLogic.navigate` accepts `focus`.

### 🐛 Fixed

- A loop name passed to a partial (`room=r`) is the whole item instead of nothing.
- A GET form with `data-wl-form` that is answered with a page shows it.
- A `RegularExpression` is converted for the HTML `pattern` attribute, so browsers no longer reject it.
- Instant-save controls of one setting share a queue; page modules are mounted in new repeater rows.

### ⚠️ Breaking

- **Templates:** a bare name equal to an active loop alias now means the loop item in partial arguments, conditions,
  `{switch:}`/`{foreach:}` sources and `{raw:…}`. Write `model:name` for the model value. Check `{raw:alias}` in
  particular: it now writes the item unescaped.
- **Templates:** some mistakes that were printed or ignored are now errors: else-if spellings, spaced or unknown
  closing tags, a `{layout:}` that is not first, a second `{else}`, unfinished block tags, and filters or operators
  such as `==` in conditions.
- The theme check reports missing `{layout:}` and `{partial:}` targets; pass a plugin's template folders if you use
  them.
- The compiled template format is 3: update the template compiler tool and rebuild.
- `Cross-Origin-Opener-Policy` is sent only over HTTPS or to this machine. Behind a proxy that ends TLS, configure
  forwarded headers or an https `publicBaseUrl`.

---

## 5.2.37-preview

<div class="rn-meta">
<span class="badge rounded-pill text-bg-warning">Preview</span>
<span class="badge rounded-pill text-bg-info">Dependencies</span>
<span class="rn-date">29 December 2026 · <code>weblogic-preview-v37</code></span>
</div>

Changes since the 5.2.36 preview below. The `samples/Showcase` site now carries WebLogic.UIKit 0.3.1.

### 🔧 Changed

- Theme assets up to **2 MB** (before: 256 KB) are kept in memory and sent precompressed, also with compression off.
  A UI kit's stylesheet and script went out uncompressed before: about 1.8 MB for WebLogic.UIKit, now about 0.4 MB.

### 🐛 Fixed

- The UI kit's stylesheets get a preload header, as `{asset:...}` stylesheets do.
- The theme preview no longer offers a folder with no pages and no parent; previewing it broke the pages of that session.
- A theme sync also drops the file content kept in memory.

### 📦 Dependencies

- CodeLogic data library 5.0.146 → 5.0.149.

---

## 5.2.36-preview

<div class="rn-meta">
<span class="badge rounded-pill text-bg-warning">Preview</span>
<span class="badge rounded-pill text-bg-danger">Security</span>
<span class="badge rounded-pill text-bg-dark">Breaking</span>
<span class="rn-date">27 December 2026 · <code>weblogic-preview-v36</code></span>
</div>

Changes since the 5.2.35 preview below. The `samples/Showcase` site now carries WebLogic.UIKit 0.3.0. **Coming from 5.1, read
[Upgrading to UI kits](guides/upgrading-ui-kits.md) first.**

#### 🔧 Changed

- The room for waiting uploads in parts is taken by what has been sent, not by what was announced.

#### 🐛 Fixed

- The [getting started](getting-started.md) and [WebLogic.UIKit](guides/web-ui-kit.md) guides: published sites keep their
  pages and styles, settings are read from where the guide says to put them, and the right package version is installed.

#### 🔒 Security

- **[Uploads in parts](guides/forms.md#large-files-in-parts) follow the page**: only who got the form can upload to it, so
  forms for signed-in users or administrators no longer take anonymous uploads.
- Uploads that are started but never sent can no longer block other people's uploads.
- Correction to 5.2.35-preview: an upload ticket of a visitor who is not signed in is not tied to that visitor.

#### ⚠️ Breaking

- From 5.2.35-preview: a client that builds the upload address itself now gets 403. Use the address in `data-wl-upload`,
  or `request.Forms.UploadAddress<TForm>(field)`.

---

## 5.2.35-preview

<div class="rn-meta">
<span class="badge rounded-pill text-bg-warning">Preview</span>
<span class="rn-date">26 December 2026 · <code>weblogic-preview-v35</code></span>
</div>

#### ✨ What's new

- **[Large files in parts](guides/forms.md#large-files-in-parts)**: mark a file field with `[WebFile(InParts = true)]` and a
  client can send it before the form, with progress, pausing and going on after a lost connection. The upload rules are the
  same. It is off unless a field asks for it, and what one visitor can leave waiting is limited. With more than one server, set `forms.partUploadFolder` to a shared folder.
- **Showcase sample** (`samples/Showcase`): an order desk built with [WebLogic.UIKit](https://zyntal-com.github.io/WebLogic.UIKit/).
- **[WebLogic.UIKit guide](guides/web-ui-kit.md)**: how to add our own web UI kit to a site.

---

## 5.2.33-preview

<div class="rn-meta">
<span class="badge rounded-pill text-bg-warning">Preview</span>
<span class="badge rounded-pill text-bg-dark">Breaking</span>
<span class="rn-date">26 December 2026 · <code>weblogic-preview-v33</code></span>
</div>

Your CSS framework is now a file, not code in WebLogic. If your site renders forms, read
[Upgrading to UI kits](guides/upgrading-ui-kits.md) first.

**An app does not start on 5.2 while its configuration has `forms.renderer` or `client.uiAdapter`.** Most existing
configuration files contain both, and some apps write them from code at every start. Remove them in both places.

#### ✨ What's new

- **[UI kits](guides/ui-kits.md)**: one JSON file describes how forms, toasts, overlays, dialogs, suggestions and widgets
  are marked up. Another framework, or its next version, needs no WebLogic update.
- **[17 ready kits](guides/ui-kits.md#ready-kits)** in `samples/ui-kits`, with the stylesheets they were tested with: Bootstrap 4, 5 and 6 (alpha 2), Tabler, Halfmoon, Bulma, Foundation, UIkit, Fomantic-UI, Materialize,
  Beer CSS, Spectre, Pico, Primer, GOV.UK, Tailwind CSS and daisyUI. Plugins can bring kits too.
- **Handlers** in C# (`IWebUiKitHandler`) and JavaScript (`WebLogic.ui.use`) for what a file cannot express.
- **[Controls that save at once](guides/client.md#controls-that-save-at-once)**: `data-wl-save` on a switch, slider,
  select, input or button saves on change, shows how it went and goes back when it failed.
- **Confirm dialog** in your site's look for `data-wl-confirm`, and `WebLogic.ui.confirm(...)` in code.
- **New form options**: a `Switch` field type, and text joined to an input (`Prefix`, `Suffix`).
- **`{ui_kit}`** in a layout loads the kit's stylesheets and scripts.

#### 🐛 Fixed

- Wizards keep the page's `class`, `submit`, `action` and kit on every step, not only the first.
- A checkbox that must be ticked (`[Range(typeof(bool), "true", "true")]`) is enforced; before, the form was accepted
  without it. It is marked as required, and your `ErrorMessage` is shown.
- `aria-busy` has the value `true`, so screen readers recognise it.

#### ⚠️ Breaking

- **`uiKit` replaces `forms.renderer` and `client.uiAdapter`.** Startup stops while an old key has a value, and names it.
- **The default look of forms is `plain`**, no longer Bootstrap 5.
- **With the `bootstrap5` kit, toasts and overlays are Bootstrap's too.** On a site without a `client.uiAdapter` setting they
  were plain.
- **Forms with an unticked consent box are refused** (see Fixed).
- **Themes compiled at build time:** update the `CodeLogic.WebLogic.TemplateCompiler` tool with the package, or the
  templates are compiled at run time (a warning is logged).
- **`{form:id renderer="…"}` is `{form:id kit="…"}`.**
- **`data-wl-confirm` opens a dialog in the page** instead of the browser's own.

#### 🗑️ Removed

- `IWebFormRenderer`, `AddFormRenderer<T>()`, the Bootstrap 5 and plain renderer classes, `FormCssClasses`, the
  `weblogic.bootstrap5` script and `WebLogic.ui.setAdapter`. The guide shows what replaces each.

---

## 5.1.32

<div class="rn-meta">
<span class="badge rounded-pill text-bg-success">Stable</span>
<span class="rn-date">21 December 2026 · <code>weblogic-v32</code></span>
</div>

A small addition to 5.1.31.

#### ✨ What's new

- **`AccountClaimedEvent`**: published when someone takes back an account registered with their unconfirmed address
  (magic link or password reset), right after `SecurityStampChangedEvent`. Subscribe to it to notify the owner, audit
  the take-over or clean up the earlier registrant's app data.

---

## 5.1.31

<div class="rn-meta">
<span class="badge rounded-pill text-bg-success">Stable</span>
<span class="badge rounded-pill text-bg-danger">Security</span>
<span class="badge rounded-pill text-bg-dark">Breaking</span>
<span class="badge rounded-pill text-bg-info">Dependencies</span>
<span class="rn-date">21 December 2026 · <code>weblogic-v31</code></span>
</div>

The stable release of both December security audits. It includes everything in
[5.1.29-preview](#5129-preview) and [5.1.30-preview](#5130-preview), and updates the dependencies. If you are on
5.1.28, read the ⚠️ Breaking sections of both previews before upgrading.

#### 🔒 Security

- **5.1.29-preview: the first December audit.**
  - Templates escape legacy tokens and loop items for their real context.
  - CSRF tokens rotate at sign-in.
  - OIDC and API-key tokens stay on their own tenant.
  - Outbound HTTP is guarded.
  - Every output-cache hit gets a fresh CSP nonce.
  - Realtime connections close when their key or grant is revoked.
- **5.1.30-preview: the final whole-code audit.**
  - A squatted account can be taken back cleanly.
  - Revoked sessions stay revoked.
  - Bearer and OIDC tokens are bound to the tenant that issued them.
  - Template partials, sections and branches are context-checked.
  - Form actions use the encoded path, so they can't post cross-site.
  - Outbound clients never use a proxy.
  - An app's output-cache policy can't undo WebLogic's rules.
  - Realtime re-checks rights and token expiry.

#### 📦 Dependencies

- **CodeLogic.Storage:** 5.0.147 (from 5.0.139). Adds public object URLs with signed, expiring tokens, and
  `Cache-Control` and `Content-Disposition` on uploads. Updates AWSSDK.S3 and Google.Cloud.Storage.V1. No breaking
  changes.
- **Everything else** (CodeLogic, CodeLogic.Data and its MySQL, PostgreSQL, SQL Server and SQLite providers,
  CodeLogic.Mail and the CodeLogic libraries) was already on the latest version.
- **Vulnerabilities:** none reported, direct or transitive.

#### ⚠️ Breaking

- **Unsafe templates** now fail to parse.
- **`RefreshAsync` after a security change** needs the user loaded with `GetCurrentUserAsync()` first.
- **User stores:** `UpdateAsync` ignores the lockout fields.
- **Introspection** of other clients' tokens is opt-in.
- **Theme asset URLs** are case-sensitive on every platform.
- **Endpoint-less middleware** gets the body limit and the CSRF check.
- **Older changes:** the two small API changes listed in 5.1.29-preview.

---

## 5.1.30-preview

<div class="rn-meta">
<span class="badge rounded-pill text-bg-warning">Preview</span>
<span class="badge rounded-pill text-bg-danger">Security</span>
<span class="badge rounded-pill text-bg-dark">Breaking</span>
<span class="rn-date">21 December 2026 · <code>weblogic-preview-v30</code></span>
</div>

The final whole-code security audit: about 60 more findings across every area, each fixed and covered by a
regression test.

#### 🔒 Security

- **Accounts and sessions:**
  - Taking back an account someone registered with your address removes their passkeys, two-factor, external
    logins and API keys, and ends their sessions.
  - A session revoked while one of its requests is running can no longer come back.
  - `RefreshAsync` no longer keeps a session alive after a security stamp change elsewhere.
  - A pending second factor only completes on its own tenant.
- **Identity provider and bearer tokens:**
  - Tokens only work on the tenant that issued them, and bearer tokens of another tenant are refused.
  - Introspection only answers for the caller's own tokens.
  - Userinfo re-checks the access token.
  - Unknown JWT key ids can no longer cause a JWKS fetch storm.
- **Templates:**
  - `{partial}`, `{rendersection}` and `{section}` may only be used in element text.
  - `{if}`/`{switch}` branches are tracked separately.
  - Comments and RCDATA/RAWTEXT elements follow the HTML spec.
  - A URL value can't turn `/` into `//host`.
  - New `|markdown_ugc` filter for visitor Markdown.
- **Forms:**
  - The default `action` and the success redirect use the encoded path (`/%5Chost` no longer posts cross-site).
  - Provider-backed autocomplete values are validated.
  - Private option providers aren't rendered to visitors who may not read them.
  - Upload markup detection looks deeper and reads UTF-16.
- **Network and caching:**
  - Guarded outbound clients never use a proxy.
  - An app's output-cache policy can't undo WebLogic's rules.
  - Cache paths are case-sensitive.
  - CMS caching respects custom access rules.
  - Requests no route matched get the body limit and the CSRF check.
- **Realtime:**
  - Bridged events can target a tenant.
  - Connections re-check permissions, and close on lockout and when their token expires.
  - Tickets refuse ended sessions.
- **Browser:** the CSRF field isn't sent to other origins, `el()` refuses `srcdoc`, and same-origin checks honour
  `<base>`.
- **SEO and themes:**
  - Markdown copies and `llms.txt` escape page text.
  - Asset letter-case tricks no longer cost a fresh compression each time.
  - Sitemap counts are cached.

#### 🐛 Fixed

- **Sign-in:**
  - Passwordless accounts are no longer locked out by password guesses.
  - Re-authentication checks the signed-in user by id.
  - Passkeys count as a second factor after a forced password change.
  - IP-bound sessions survive restarts.
  - `max_age=0` works.
- **Forms:**
  - Repeater indexes stay consistent through validation and file binding.
  - A required file from an earlier wizard step no longer blocks completion.
  - Large JPEG metadata is accepted.
- **Hosting:** a timeout in an audit sink or other background service no longer stops the host.
- **Client:**
  - Realtime no longer opens duplicate connections.
  - Fast dashboard moves no longer cause false 409s, and saving no longer drops hidden widgets.
  - GET forms work.
  - Back over an `#anchor` keeps unsaved input.
- **Other:**
  - The HTML sanitizer no longer swallows content after `<embed>` or a lone `<option>`.
  - Theme syncs clear every theme cache.
  - Static export skips unsafe paths instead of aborting.

#### 🔧 Changed

- **New members with default implementations**, so existing custom stores keep compiling:
  `IWebSessionStore.UpdateAsync`, `IWebCredentialValidator.ValidateUserAsync` and
  `IWebCmsEntryAccess.SameForEveryAnonymousReader`.
- **New APIs:** `WebIdentity.ExpiresAt`, `WebOidcClient.MayIntrospectAnyToken` and `IWebThemeCache`.
- **Client requests:** `http.request` keys only cancel earlier GET/HEAD requests; other methods queue.
- **CMS:** `tenant_id` columns hold 128 characters.

#### ⚠️ Breaking

- **Templates** that were already unsafe now fail to parse with a clear message.
- **Sessions:** `RefreshAsync` after a security change needs the user loaded with `GetCurrentUserAsync()` first.
- **User stores:** `UpdateAsync` no longer writes the lockout fields; use `IWebUserLockoutStore`.
- **Identity provider:** introspecting other clients' tokens needs `MayIntrospectAnyToken`.
- **Themes:** asset URLs must match the file name's letter case on every platform.
- **Middleware:** endpoint-less middleware is now covered by the body limit and the CSRF check.

---

## 5.1.29-preview

<div class="rn-meta">
<span class="badge rounded-pill text-bg-warning">Preview</span>
<span class="badge rounded-pill text-bg-danger">Security</span>
<span class="badge rounded-pill text-bg-dark">Breaking</span>
<span class="rn-date">20 December 2026 · <code>weblogic-preview-v29</code></span>
</div>

The December 2026 security audit: every finding checked, fixed and covered by a regression test.

#### 🔒 Security

- **Templates:** `{{legacy}}` tokens and bare loop items are escaped for the context they are in. `|json` inside a
  quoted script string is refused. `</scripture>` no longer ends a script. Blocks nested more than 64 deep are refused.
- **Accounts and sign-in:**
  - A CSRF token from before sign-in no longer works after it.
  - Suspended or disabled users can no longer finish a password change or refresh a session.
  - E-mail verification links are tied to the address they were sent to.
  - A provider identity linked to one account can no longer be linked to another.
- **Identity provider:**
  - Approving a pending request needs the fresh sign-in it asked for.
  - Opaque tokens and API keys only work on their own tenant.
  - The JWT `typ` header is checked by default.
  - A refresh-token retry gives nothing once the account is disabled.
  - Signing key files are created readable by the owner only.
- **Network:**
  - `X-Forwarded-Host` must be a host name.
  - Steam sign-in assertions work once.
  - Outbound HTTP has redirect and size limits and checks addresses.
  - Realtime refuses `Origin: null` and endless fragmented WebSocket messages.
- **Browser:**
  - Swapped HTML is defused more thoroughly.
  - Widget, dashboard and passkey responses from another origin are ignored.
  - `navigate()` stays on the site unless told otherwise.
  - Form fields named `__proto__` stay plain fields.
- **Caching:**
  - Each output-cache hit gets a fresh CSP nonce, so visitors no longer share one.
  - `{asset:…}` URLs are cached per theme.
  - Static export hashes only blocks the server authorised.
- **Content:**
  - CMS redirects never reveal hidden entries, and preview links can be revoked.
  - Markdown links follow the URL policy.
  - Uploads that look like HTML are no longer stored as `text/html`.
- **Realtime:** API keys and OAuth grants revoked on another node close this node's connections too.
- **CSRF:** `AllowCrossSitePost()` now only skips the origin checks. A post that carries the session cookie still
  needs the token.

#### ✨ What's new

- `WithoutCsrf()` for endpoints that never take a CSRF token, such as OAuth token endpoints.
- `localization.switchRequiresPost`: change the culture only through a form post with the CSRF token.
- `IWebRealtimeGrantCheck`, which the identity provider registers.
- `RevokePreviewsAsync` and `POST …/entries/{id}/preview/revoke` in the CMS.

#### ⚠️ Breaking

- `WebExternalLoginFlow.LinkAsync` returns `Task<Result>`. Check it: a link can now be refused (409).
- `AllowCrossSitePost()` keeps the CSRF token for cookie sessions. Use `WithoutCsrf()` where no token is possible.
- E-mail verification links sent before this version stop working. Send new ones.

---

## 5.1.28

<div class="rn-meta">
<span class="badge rounded-pill text-bg-success">Stable</span>
<span class="badge rounded-pill text-bg-info">Dependencies</span>
<span class="rn-date">19 December 2026 · <code>weblogic-v28</code></span>
</div>

#### 🐛 Fixed

- Concurrent writes of different new keys no longer deadlock on MySQL. CodeLogic.Data inserts first instead of
  locking a range, so a burst of sign-ins no longer risks a 503.

#### 📦 Dependencies

- CodeLogic.Data 5.0.146.

---

## 5.1.27

<div class="rn-meta">
<span class="badge rounded-pill text-bg-success">Stable</span>
<span class="rn-date">19 December 2026 · <code>weblogic-v27</code></span>
</div>

#### 🐛 Fixed

- Sitemaps and feeds show properly in the browser's XML viewer. XML responses get their own CSP, which allows no
  script and only inline styles.
- IndexNow always posts one `Submit` call whole, with no split and no duplicate post.

---

## 5.1.26

<div class="rn-meta">
<span class="badge rounded-pill text-bg-success">Stable</span>
<span class="rn-date">19 December 2026 · <code>weblogic-v26</code></span>
</div>

#### ✨ What's new

- `RequireAnyPermission(...)`: the user needs one of the listed permissions.
- `EvictsCacheTags(...)`: write routes evict cache tags after a successful request.
- `IWebHttpStatus`: an exception chooses its own HTTP status.
- `WebDataException`: data-store failures answer 503, 409 or 400 instead of 500.
- `AllowedClasses`: the sanitizer keeps exact class names.

#### 🐛 Fixed

- Cancelled data-store calls are treated as cancellations, not unhandled errors.
- The output cache no longer locks, so one aborted request cannot fail every waiting one.
- Configured rate-limit policies no longer remove the built-in `login`, `api` and `forms` policies.

---

## 5.1.25

<div class="rn-meta">
<span class="badge rounded-pill text-bg-success">Stable</span>
<span class="badge rounded-pill text-bg-dark">Breaking</span>
<span class="rn-date">19 December 2026 · <code>weblogic-v25</code></span>
</div>

**WebLogic 5.1 is stable.** Read [Upgrading to 5.1](guides/upgrading-to-5.1.md) first. Pin `5.0.*` until you have.

#### ✨ What's new

- Upload limits chosen per request (`IWebUploadRules`) and a total limit per file field.
- CMS entries readable only by signed-in readers or staff (`IWebCmsEntryAccess`).
- A multi-tenant identity provider: client stores, per-tenant clients and per-tenant issuers.
- One person can have an account in two tenants (`IWebUserTenantStore`).
- Account e-mail links per tenant host (`IWebAccountLinkBase`).
- User listing for admin screens (`IWebUserListStore`).

#### 🐛 Fixed

- Partial navigation works under Trusted Types.
- Plain form inputs follow dark themes through CSS custom properties.

---

## 5.1.24-preview

<div class="rn-meta">
<span class="badge rounded-pill text-bg-warning">Preview</span>
<span class="badge rounded-pill text-bg-dark">Breaking</span>
<span class="rn-date">19 December 2026 · <code>weblogic-preview-v24</code></span>
</div>

The first 5.1 build.

#### ✨ What's new

- **Identity provider:** the `CodeLogic.WebLogic.Identity` add-on, an OpenID Connect provider for your other apps.
- **CMS:** the `CodeLogic.WebLogic.Cms` and `CodeLogic.WebLogic.Cms.Data` add-ons, for content with revisions, publishing,
  preview links and a delivery API.
- **API docs:** OpenAPI 3.1 documents, and API versions with `MapApiVersion("v1")` and deprecation headers.
- **Templates and themes:**
  - Template inheritance with `{extends}`, `{block}` and `{parent}`.
  - Derived themes and typed theme settings.
  - Per-request theme selection and preview.
  - Conditions with `and`, `or` and `not`.
- **Search and crawlers:** sitemap indexes and streamed sitemaps, robots.txt presets for AI crawlers, crawler
  verification, `llms.txt` and Markdown copies of pages.
- **Speed:** Speculation Rules and faster rendering with far less garbage.
- **Server-to-server:** `IWebOutboundSender` for back-channel logout and webhooks.

#### ⚠️ Breaking

- `siteOrigins` replaces `security.csrf.trustedOrigins`. Other applications get CORS policies.
- Trusted Types are enforced.
- Realtime tickets are single-use.
- The sanitizer drops `class` except allowed prefixes.
- `auth.requireConfirmedEmail` defaults to `true`.
- JOSE types moved to `CL.WebLogic.Security.Jose`.

---

## 5.0.23-preview

<div class="rn-meta">
<span class="badge rounded-pill text-bg-warning">Preview</span>
<span class="rn-date">13 November 2026 · <code>weblogic-preview-v23</code></span>
</div>

#### 🔧 Changed

- Pages render through pooled builders and go to the response without an extra string copy.
- Path globs and form field patterns are compiled once.

---

## 5.0.22

<div class="rn-meta">
<span class="badge rounded-pill text-bg-success">Stable</span>
<span class="rn-date">10 November 2026 · <code>weblogic-v22</code></span>
</div>

#### 🐛 Fixed

- Pages from the output cache had every script and style blocked. A hit now answers with the nonce its HTML was
  rendered with. 5.1.29-preview goes further and gives every hit a fresh nonce.

---

## 5.0.21

<div class="rn-meta">
<span class="badge rounded-pill text-bg-success">Stable</span>
<span class="badge rounded-pill text-bg-info">Dependencies</span>
<span class="rn-date">10 November 2026 · <code>weblogic-v21</code></span>
</div>

**WebLogic 5.0 is stable**, published the day .NET 11 was released.

#### 📦 Dependencies

- The released .NET 11 SDK (`11.0.100`), stable CodeLogic `5.0.37` and stable CodeLogic.Libs.
- CodeLogic.Data entity-cache fix, and compiled queries are no longer planned again for every transaction.

---

## 5.0.20-preview

<div class="rn-meta">
<span class="badge rounded-pill text-bg-warning">Preview</span>
<span class="badge rounded-pill text-bg-info">Dependencies</span>
<span class="rn-date">9 November 2026 · <code>weblogic-preview-v20</code></span>
</div>

#### 📦 Dependencies

- CodeLogic `5.0.35-preview`, CodeLogic.Libs `5.0.118-preview` and CodeLogic.Data `5.0.119-preview`.
- MySQL and PostgreSQL connections are reset only when they carry session state.
- Key lookups and the entity cache are faster.

---

## 5.0.19-preview

<div class="rn-meta">
<span class="badge rounded-pill text-bg-warning">Preview</span>
<span class="badge rounded-pill text-bg-danger">Security</span>
<span class="rn-date">7 November 2026 · <code>weblogic-preview-v19</code></span>
</div>

#### 🔒 Security

- Adopts the audited CodeLogic.Libs.
- TOTP, country rules and DNSBL checks use the new `Result` APIs. A failed DNSBL check is cached only briefly.
- Git theme results are handled.

---

## 5.0.18-preview

<div class="rn-meta">
<span class="badge rounded-pill text-bg-warning">Preview</span>
<span class="badge rounded-pill text-bg-danger">Security</span>
<span class="rn-date">1 November 2026 · <code>weblogic-preview-v18</code></span>
</div>

#### 🔒 Security

- CodeLogic `5.0.34-preview` and CodeLogic.Libs `5.0.116-preview` carry the 1 November security audit fixes:
  - Masked config secrets are never saved, and config files are owner-only on Unix.
  - Git credentials are scoped to the configured host.
  - Backup restores are validated.
  - Mail headers and attachments are checked more strictly.

---

## 5.0.17-preview

<div class="rn-meta">
<span class="badge rounded-pill text-bg-warning">Preview</span>
<span class="badge rounded-pill text-bg-dark">Breaking</span>
<span class="rn-date">1 November 2026 · <code>weblogic-preview-v17</code></span>
</div>

The first 5.0 build. Read [Upgrading to 5.0](guides/upgrading-to-5.md).

#### ⚠️ Breaking

- .NET 11, C# 15 and CodeLogic 5.0. Every assembly is strong-named.
- `CodeLogic.WebLogic.Data` replaces `CodeLogic.WebLogic.MySql`. It works with MySQL, PostgreSQL, SQL Server and
  SQLite through CL.Data.

#### ✨ What's new

- `WebResult.Problem(error)`: a failed result answers with the status that fits its error kind.
- `WebAuthErrorCodes`, the account error codes as constants.
- `WebDataTables.For(...)` lists the tables an app uses, for migration tools.

#### 🗑️ Removed

- `CodeLogic.WebLogic.MySql` and `config.mysql.json`. Use `UseDataStores()` and `config.data.json`.

---

Older releases (4.9 previews) are in the
[CHANGELOG](https://github.com/zyntal-com/CL.WebLogic2/blob/main/CHANGELOG.md).
