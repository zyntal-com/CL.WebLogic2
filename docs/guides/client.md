# JavaScript client

The client is a set of hand-written ES2022 modules with no dependencies, bundled by WebLogic's own
build tool and served from the assembly as `/_weblogic/client/weblogic.{hash}.js` (immutable cache,
Brotli/gzip). `{weblogic_scripts}` in your layout adds it with its configuration and the CSP nonce.
Type definitions: `weblogic.d.ts` in the package.

The runtime is available as `window.WebLogic` and in the `wl:ready` event:

```js
document.addEventListener('wl:ready', ({ detail: wl }) => {
  wl.ui.toast('Welcome back', 'success');
});
```

## Modules

| Area | What it does |
|---|---|
| `http` | `get`, `post`, `request`: adds the CSRF header for same-origin requests (fetching a token on demand), keyed requests (see below), timeouts, parses ProblemDetails. `post(url, value)` sends `value` as JSON; for form posts and uploads use `request(url, { method: 'POST', form })` (see below) |
| `forms` | Enhances `data-wl-form`: validates with the server's schema, conditional fields, repeaters, upload progress, double-submit guard, shows server errors, runs result commands. `method="get"` forms send their values in the query string, and when the answer is a whole HTML document (starting with `<!doctype html>` or `<html>`) the client navigates to it, while JSON, fragments and HTML snippets are handled as a form result; the CSRF field is never sent to another site |
| `navigation` | Partial navigation: swaps `data-wl-shell`, updates title and meta, restores scroll and focus. Opt out per link with `data-wl-nav="off"`. A page with another layout loads in full (see below). Back or Forward over an in-page `#anchor` jump only scrolls; the page is not fetched again |
| `modules` | `WebLogic.modules.define('chart', (el, wl) => () => cleanup)` mounted on `data-wl-module="chart"`, unmounted when swapped out |
| `widgets` | Widget refresh (`data-wl-refresh`), actions (`data-wl-action="/url"` with `data-wl-payload`, `data-wl-confirm` (asked in a dialog), `data-wl-target`, `data-wl-swap`) |
| `dashboard` | Layout editing: drag and drop, keyboard moves, add, remove, optimistic-concurrency save (saves of one dashboard run one after the other, each with the version the previous one answered) |
| `realtime` | SSE/WebSocket connect, reconnect with back-off (at once when the browser comes back online), `Last-Event-ID`, `subscribe(type, handler)` |
| `passkeys` | WebAuthn ceremonies from the server's JSON options: `data-wl-passkey="signin\|register\|verify\|autofill"` buttons, `signIn`, `register`, `verify`, `startAutofill` ([Passkeys](passkeys.md)) |
| `commands` | Allowlisted server commands: toast, overlay, redirect/navigate (local URLs only), reload, replace, remove, addClass, removeClass |
| `ui` | Toasts, overlays, field errors, progress bar, screen-reader announcements, the confirm dialog, marked up by the [UI kit](ui-kits.md) |
| `save` | Controls that save when they change (`data-wl-save`, see below) |
| `dom` | Safe builders (`el`, `append`, `swap`, `readJson`); untrusted strings are never assigned to `innerHTML`. `parseHtml`/`swap` go through the `weblogic` Trusted Types policy and remove scripts, `on*` handlers and `javascript:` URLs |

## Requests

```js
const { data } = await wl.http.get('/api/quota');                                   // JSON parsed when the response is JSON
await wl.http.post('/api/theme', { theme: 'dark' });                                // body: JSON
const form = new FormData(); form.append('file', file); form.append('bucket', 'forum');
await wl.http.request('/api/media', { method: 'POST', form });                       // body: multipart (or URLSearchParams)
await wl.http.request('/search?q=' + encodeURIComponent(q), { key: 'search' });      // a newer GET with the same key aborts the older one
await wl.http.request('/api/order', { method: 'PUT', json: order, key: 'order' });  // writes with the same key run in turn
```

A `key` makes a newer GET or HEAD cancel the older one still in flight (an outdated read is worth nothing). Other
methods with the same key are never cancelled: the server may already have acted on the first one, so the
next one waits for it and then runs. A cancelled request rejects with an `AbortError`; the built-in forms,
widgets and dashboards ignore it. Whether a URL is on this site is judged after resolving it against
`document.baseURI`, the way `fetch` resolves it.

Every same-origin request carries the CSRF header, so POST routes accept them without a token field. Calls
resolve to `{ data, status, headers, response }` (`data` is parsed JSON or text). A non-2xx response throws
an `HttpError` with `status`, `problem` (ProblemDetails: `title`, `detail`, `errors`; a plain `message` field
counts as the detail) and `data` (the parsed body as it came, for errors in another shape); a stale CSRF token
is refreshed and the request retried once.

## Partial navigation and layouts

Partial navigation only swaps the shell when the next page uses the same layout. The layout is the
shell's `data-wl-layout` attribute when the theme sets one; otherwise WebLogic writes the document's
outermost template (its top layout) into the `wl-config` block and the client compares that. A page with
another layout is loaded normally. Set `data-wl-layout` yourself to group layouts that share a shell (two
layouts with the same value swap into each other).

A normal load also happens when the next page needs something only a load brings: an executable
`<script src>` or a stylesheet in `<head>` (without `data-wl-head`) that the current document has not loaded,
or a response sent as a download.

### Page scripts after a swap

A script runs once per document; swapped-in markup runs nothing. So load page scripts from the layout
(every page of that layout then has them, and navigating between those pages swaps) and attach behaviour
with modules, which are mounted on every swapped-in page and unmounted before it is replaced:

```js
document.addEventListener('wl:ready', ({ detail: wl }) => {
  wl.modules.define('ticket', (element) => {
    const timer = setInterval(refresh, 60000);
    return () => clearInterval(timer);       // runs before the element is swapped out
  });
});
```

```html
<section data-wl-module="ticket">...</section>
```

Modules are also mounted in a repeater item added in the browser, and cleaned up when it is removed.

Listeners on `document` or `window` survive swaps: add them once, outside a module (or remove them in its
cleanup). Parts of the layout outside the shell are not touched; update them on `navigate:end`, whose detail
carries the fetched `document` (inert, without the nodes that were swapped in):

```js
wl.on('navigate:end', ({ document: next }) => { /* copy a counter, move the active menu item */ });
```

The click handler sits on `window`, so a handler on the link or the document that calls `preventDefault()`
wins. Under the default policy nothing in a swap needs a Trusted Types policy of yours. A `<style>` block of
the fetched page that carried that response's nonce is given the current document's nonce.

## Filters applied by the server

A search field and some selects whose choice belongs in the address:

```html
<form method="get" action="/devices" data-wl-filter>
  <input type="search" name="q" value="{query:q}">
  <select name="room">…</select>
  <button>Show</button>
</form>
```

With `data-wl-filter` the client navigates when the form is submitted or one of its selects changes: partially
where the page has a `data-wl-shell`, otherwise with a normal load. Empty fields are left out of the address, the
page does not scroll, and the focused control keeps the focus. Without script it is an ordinary GET form (keep a
submit button). Use it instead of `data-wl-form`, not with it: the client does not validate a filter form. It
must be a `get` form; other methods, another `target` and other sites are left to the browser.

## Signing in again

A request refused because the sign-in is too old ([step-up](authentication.md#step-up-recent-sign-in)) is answered
with `401` and `WWW-Authenticate: WebLogic error="reauthentication_required"`. For each one, from actions, forms,
uploads, dashboards, saves or `WebLogic.http`, the client publishes `auth:reauthenticate` on the bus, with
`url` (the refused request), `returnUrl` (this page), `confirmUrl` (the route's login page with `reauth=1` and
`returnUrl`) and `background` (true for requests the page made by itself, such as a timed refresh; `WebLogic.widgets.refresh` called by you is
not one).

Set `client.redirectOnReauthentication` to have the client go to `confirmUrl`. It is off by default, because
what was typed on the page is lost and the refused request is not sent again. A handler keeps the person on the
page, for example to ask in a dialog of its own:

```js
wl.on('auth:reauthenticate', (detail, event) => {
  event.preventDefault();          // no redirect
  openPasswordDialog(detail.returnUrl);
});
```

Background requests never leave the page. `confirmUrl` is only ever a path on this site.

## Controls that save at once

`data-wl-save` sends a control's value when it changes: a checkbox or switch, a slider, a select, a text or number input,
or a button.

```html
<div data-wl-field="alerts">
  <label><input type="checkbox" role="switch" name="alerts" data-wl-save="/api/settings"> Alerts</label>
  <span data-wl-save-status></span>
</div>
<input type="range" name="volume" min="0" max="10" value="4" data-wl-save="/api/settings" aria-label="Volume">
<button type="button" name="pinned" aria-pressed="false" data-wl-save="/api/settings">Pin</button>
```

```csharp
b.MapApi("/api/settings", async (r, ct) =>
{
    var change = await r.ReadJsonAsync<SettingsChange>(ct);            // { "alerts": true }: only what changed
    return await settings.ApplyAsync(r.Identity.UserId!, change, ct) ? WebResult.NoContent() : WebResult.Problem(400, "Not allowed.");
}, "POST");
```

- **Value:** `true`/`false` for a checkbox, switch or toggle button (`aria-pressed`, or `role="switch"` with
  `aria-checked`), a number for sliders and number inputs, otherwise text, under the control's `name`
  (`data-wl-save-name` overrides it). `data-wl-payload` adds JSON, `data-wl-method` changes the method and
  `data-wl-confirm` asks first.
- **Order:** one request at a time per setting. Controls that send to the same URL with the same method, name and
  `data-wl-payload` are one setting (two switches for it, or one button per choice), so answers cannot overtake each
  other. While a request runs only the newest value of switches, sliders, selects and text waits, whichever control it
  came from; a control whose value was replaced then shows what was saved. Plain buttons are actions of their own: every
  one clicked is sent, in the order of the clicks (a double click once). A slider waits a moment for held arrow keys.
  The other controls of a setting are not changed to match.
- **Failure:** any error, `{ "ok": false, "message": "…" }` or a redirect puts the control back to the last value the
  server confirmed and shows a toast. Text someone typed is not taken away: it stays, marked as not saved. After a lost connection the server may have saved all the same.
- **Success:** any other 2xx answer. `{ "value": … }` corrects the control, `message` shows a toast and `commands` run.
- **Feedback:** `data-wl-save-state` is `saving`, `saved` or `failed` on the control, `[data-wl-save-status]` in the same
  field shows it as text (`data-wl-save-saving`, `-saved`, `-failed` change the words for one control;
  [`client.saveFailed`](#failure-messages) the failure text for the site), and it is announced to screen
  readers. The control is never disabled, so it keeps the focus.
- **Events** on the control: `wl:save` (cancelable), `wl:save-success`, `wl:save-error`. `WebLogic.save(element)` saves now.

Keep these controls outside a `data-wl-form`, which would send them again. Radio buttons, files, passwords and multiple
selects are not supported. Without JavaScript nothing is saved, so offer a form where that matters.

## Failure messages

The client's own failure messages are English. Give your [localizer](localization.md) a `client.{key}` text to replace
one; the page configuration carries the ones it has in the request's culture:

| Key | English |
| --- | --- |
| `client.saveFailed` | Not saved |
| `client.timeout` | The request timed out. |
| `client.failed` | Something went wrong. Please try again. |
| `client.actionFailed` | The action failed. |
| `client.dashboardReloaded` | This dashboard was changed elsewhere and has been reloaded. |
| `client.dashboardFailed` | The dashboard could not be saved. |
| `client.passkeyFailed` | The passkey could not be used. |
| `client.networkError` | Network error |
| `client.requestFailed` | Request failed ({status}) |

The last two stand in when an error answer has no title of its own. A message the server sends is shown as it is.

## UI kits and handlers

Toasts, overlays, the confirm dialog, field errors and suggestions are marked up by the site's [UI kit](ui-kits.md).
`WebLogic.ui.use({ toast, overlay, confirm, showErrors, fieldError, clearErrors, ... }, kit?)` replaces single methods in
code ([Code for the rest](ui-kits.md#code-for-the-rest)); any method you leave out stays standard.

`await WebLogic.ui.confirm('Delete it?', { title, confirm, cancel, variant })` asks in a modal dialog and gives `true` or
`false`. When partial navigation replaces the page, or the question cannot be shown, the answer is `false`.
`data-wl-confirm` on an action does the same, with `data-wl-confirm-title`, `-ok`, `-cancel` and `-variant`.

## Safety rules the client follows

- HTML from the server is only swapped in from same-origin responses marked as WebLogic fragments.
- Scripts in swapped HTML do not run; inert data blocks (`application/json`, `application/ld+json`, ...) are kept.
- Redirect and navigate commands accept local URLs only.
- The CSRF token is only sent to the same origin.

## Testing

`/_weblogic/tests` (Development, `client.testPageInDevelopment`) runs the client's browser test suite.
CI runs the same page in headless Chrome. Logic without the DOM is covered by `node --test`.
