# WebLogic.UIKit

[WebLogic.UIKit](https://github.com/zyntal-com/WebLogic.UIKit) is our own web UI kit for CL.WebLogic: one stylesheet and
one script, 16 themes in light and dark, five sizes, its own icons, and elements for forms, tables, charts, menus and
more. It is not part of the NuGet package. You copy its files into your site and turn them on as a [UI kit](ui-kits.md).

- **[Component docs and live demo](https://zyntal-com.github.io/WebLogic.UIKit/)**: every element, with its HTML.
- [Releases](https://github.com/zyntal-com/WebLogic.UIKit/releases): a zip of the kit and a one-file demo.
- `samples/Showcase` in this repository is a whole site built with it.

This page is written for kit 0.3.3 and needs CL.WebLogic 5.2.35 or newer (a preview, or any 5.2 release). Some things
on it need a newer version, and say so. While the newest stable package is still 5.1, `dotnet add package CodeLogic.WebLogic`
installs that one, which has no UI kits: add the package with `--prerelease` instead. With 5.2.37 or newer the kit's
files also go out compressed; with an older version turn on `compression.enabled`. The kit is an early preview, so names
may still change.

## 1. Copy the kit into your site

Start with a site that runs ([Getting started](../getting-started.md), with the package version above). Then unzip a release into the site folder, or,
with a clone of the kit and Node installed, run this in the clone:

```bash
node tools/put.mjs path/to/your/site
```

You get `themes/weblogic-ui/` and `ui-kits/weblogic-ui.uikit.json`. Do not edit them: an update replaces them.

## 2. Turn it on

```csharp
builder.AddCodeLogicWebLogic(web =>
{
    web.AddUiKit("ui-kits/weblogic-ui.uikit.json");
    // your stores, forms and contributors
});
```

Choose the kit and a theme of your own in `codelogic/Libraries/CL.WebLogic/config.weblogic.json`, **in the project
folder** (create the file if it is not there; settings you leave out keep their defaults):

```json
{
  "uiKit": "weblogic-ui",
  "theme": { "localPath": "themes/mysite" }
}
```

The application does not read that file where it is. With the `FrameworkRootPath = "codelogic"` of Getting started it
reads the `codelogic` folder next to the built application (`bin/Debug/net11.0/codelogic/…` under `dotnet run`), where it
writes a file with the defaults when there is none. The lines below copy yours there on every build and publish, so edit
the one in the project folder. They also publish the theme, whose pages and styles a publish otherwise leaves out.

In the `.csproj`:

```xml
<ItemGroup>
  <Content Update="codelogic\Libraries\**\config.*.json" CopyToOutputDirectory="Always" CopyToPublishDirectory="Always" />
  <Content Update="ui-kits\*.json" CopyToOutputDirectory="PreserveNewest" CopyToPublishDirectory="PreserveNewest" />
  <None Update="themes\**\*" CopyToPublishDirectory="PreserveNewest" />
  <Content Update="themes\**\*" CopyToPublishDirectory="PreserveNewest" />
</ItemGroup>
```

Start a published site from its own folder (`cd publish` and then `dotnet MySite.dll`): the theme is looked for in the
folder the application is started in.

## 3. Your theme and layout

Your theme is a folder **beside** `themes/weblogic-ui`, with the kit as its parent. A site that uses the `theme` folder
moves it to `themes/mysite`.

`themes/mysite/theme.json`:

```json
{ "name": "My site", "parent": "weblogic-ui" }
```

`themes/mysite/layouts/main.html`:

```html
<!doctype html>
<html lang="en" data-wui-theme="pebble" data-wui-scheme="auto" data-wui-size="m">
<head>
  <meta charset="utf-8">
  <meta name="viewport" content="width=device-width, initial-scale=1">
  <title>My site</title>
  {ui_kit}
  <link rel="stylesheet" href="{asset:site.css}">
  {weblogic_scripts}
</head>
<body class="wui">
<div class="wui-app">
  <aside class="wui-side">
    <a class="wui-brand" href="/">My site</a>
    <nav aria-label="Main">
      <ul class="wui-nav" data-current>
        <li><a class="wui-icon-home" href="/">Home</a></li>
        <li><a class="wui-icon-mail" href="/contact">Contact</a></li>
      </ul>
    </nav>
  </aside>
  <header class="wui-top"><strong>My site</strong></header>
  <main class="wui-main" data-wl-shell>
{renderbody}
  </main>
</div>
</body>
</html>
```

`{ui_kit}` writes the kit's stylesheet and script; your own CSS goes after it. Put your `site.css` in
`themes/mysite/assets`. Keep scripts in files: the Content-Security-Policy does not run inline scripts.

| Attribute on `<html>` | Values |
|---|---|
| `data-wui-theme` | `plainsong` (default), `ledger`, `linocut`, `marginalia`, `pebble`, `kiln`, `switchyard`, `broadside`, `glasshouse`, `telex`, `planroom`, `velvet`, `waymark`, `enamel`, `foldwork`, `uplink` |
| `data-wui-scheme` | `auto`, `light`, `dark` |
| `data-wui-size` | `xs`, `s`, `m`, `l`, `xl` |

A page is an ordinary template that starts with `{layout:layouts/main}`.

## Forms

`{form:contact}` needs nothing extra: WebLogic writes the form with the kit's classes, and dates, multi-selects, ranges,
files, switches and HTML fields (a rich text editor, from kit 0.3.2) get the kit's controls. The server still sanitises
the HTML. More in the
[kit's forms guide](https://zyntal-com.github.io/WebLogic.UIKit/guide/forms.html).

### Uploads in parts

Needs CL.WebLogic 5.2.35 or newer (a preview, or any 5.2 release).

```csharp
[WebFile(InParts = true, Extensions = ".pdf,.mp4", MaxBytes = 200_000_000, MaxFiles = 3)]
public List<WebUploadedFile> Attachments { get; set; } = [];
```

The kit's file field then sends each file before the form, with progress and pause (from kit 0.3.2 the drop zone and
the image editor do too, on such a field). You write no endpoint. Read the
limits first: [Large files in parts](forms.md#large-files-in-parts).

Files posted by a drop zone or image editor, signatures, drag order and messages: see
[Server side of the kit's controls](kit-controls.md) (CL.WebLogic 5.2.39 or newer).

## Live values

An element with `data-wui-live` follows a value you publish; `data-wui-send` posts a change to a route of yours.

```html
<span data-wui-live="room.temp" data-decimals="1" data-unit=" °C">-</span>
<label class="wui-check"><input class="wui-box wui-switch" type="checkbox" role="switch"
  data-wui-live="lamp" data-wui-send="/save"> Lamp</label>
```

```csharp
b.MapApi("/save", async (r, ct) =>
{
    var hub = r.GetRequiredService<WebRealtimeHub>();
    await hub.PublishAsync("wui.live", new Dictionary<string, object> { ["room.temp"] = 21.5 },
        WebRealtimeAudience.Public, cancellationToken: ct);
    return WebResult.Json(new { message = "Saved" });
}, "POST").AllowAnonymous();
```

The browser has to be connected: set `"realtime": { "clientAutoConnect": true }` in the configuration. Everybody in the
audience gets the value, so pick the narrowest one. More in
[live values and state](https://zyntal-com.github.io/WebLogic.UIKit/guide/live-and-state.html).

## Server data grid

```html
<table class="wui-table" data-wui="grid" data-src="/grid/orders" data-mode="server" data-page-size="10" data-key="id">
  <thead><tr>
    <th scope="col" data-field="id">Order</th>
    <th scope="col" data-field="customer">Customer</th>
    <th scope="col" data-field="amount" data-type="money">Amount</th>
  </tr></thead>
</table>
```

The grid asks `GET /grid/orders?page=2&size=10&sort=-amount&q=text` and reads a `WebPagedResult`. Column filters
(`data-filter`, kit 0.3.2) add `f.<column>` parameters, and grouping adds `group`:

```csharp
// orders is a list of records with Id, Customer and Amount
b.MapApi("/grid/orders", (r, _) =>
{
    var size = int.TryParse(r.GetQuery("size"), out var asked) ? asked : 25;
    var page = WebPagination.Create(WebPagination.ParsePage(r), size, orders.Length);
    var sorted = r.GetQuery("sort") == "-amount" ? orders.OrderByDescending(o => o.Amount) : orders.OrderBy(o => o.Id);
    return ValueTask.FromResult<WebResult>(WebResult.Json(page.Apply(sorted)));
});
```

This short route ignores search, filters and most sort names. [`WebGridColumns<T>`](data-grids.md) (CL.WebLogic 5.2.38
or newer) reads them against a list of allowed columns. The kit can also edit rows, export and save views; the server
must check every change itself. Show each person only their own rows: see the server contract in the
[data table guide](https://zyntal-com.github.io/WebLogic.UIKit/guide/data.html).

## Full-screen sign-in and error pages

These have no menu, so give them a layout of their own, `themes/mysite/layouts/screen.html`:

```html
<!doctype html>
<html lang="en" data-wui-theme="pebble" data-wui-scheme="auto">
<head>
  <meta charset="utf-8">
  <meta name="viewport" content="width=device-width, initial-scale=1">
  <title>{model:page_title}</title>
  {ui_kit}
  {weblogic_scripts}
</head>
<body class="wui">{renderbody}</body>
</html>
```

`themes/mysite/errors/error.html` is used for every error status without a page of its own (`errors/404.html`). The
countdown appears when the response has a `Retry-After` and needs CL.WebLogic 5.2.38 (`{model:wait}`):

```html
{layout:layouts/screen}
<main class="wui-full wui-full-center" data-wui="full">
  <div class="wui-full-panel">
    <p class="wui-full-code">Error {model:status_code}</p>
    <h1>{model:reason}</h1>
    {if:model:wait}<output data-wui="countdown" data-seconds="{model:wait}">Try again in</output>{/if}
    <div class="wui-full-actions">
      <a class="wui-button" href="/">Home</a>
      <button class="wui-button wui-line" type="button" data-screen-back>Go back</button>
    </div>
  </div>
</main>
```

A sign-in page is a template in the same frame, on a route that allows anonymous visitors. Name it in the configuration,
`"security": { "loginPath": "/sign-in" }`, and pages that need a signed-in person redirect there with a `returnUrl`.
The kit's [full-screen pages guide](https://zyntal-com.github.io/WebLogic.UIKit/guide/screens.html) has the frames, the
ready-made pages and the sign-in code.
