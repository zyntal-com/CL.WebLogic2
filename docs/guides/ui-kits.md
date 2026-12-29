# UI kits

WebLogic knows no CSS framework. A **UI kit** tells it how yours wants things marked up: form fields, errors, wizard
steps, toasts, overlays, the confirm dialog, suggestions and widget wrappers. A kit is one JSON file, so another
framework, or its next version, is another file and no code.

- `plain` is built in. It needs no framework and is styled by `weblogic.css` (and its `--wl-*` custom properties).
- [`samples/ui-kits`](https://github.com/zyntal-com/CL.WebLogic2/tree/main/samples/ui-kits) has ready kits, listed below. Copy
  the one you need into your project and change it as you like.

Want a look of its own instead of another framework? [WebLogic.UIKit](web-ui-kit.md) is our own web UI kit, with its
stylesheet, script and kit file.

## Ready kits

| Kit | Made for | Good to know |
|---|---|---|
| `bootstrap4` | Bootstrap 4.6.2 | |
| `bootstrap5` | Bootstrap 5.3 | |
| `bootstrap6` | Bootstrap 6.0.0-alpha.2 | An alpha: check it again when you update |
| `tabler` | Tabler 1.8.6 | Extends `bootstrap5`: register both |
| `halfmoon` | Halfmoon 2.0.2 | Extends `bootstrap5`: register both |
| `bulma` | Bulma 1.0.4 | |
| `foundation` | Foundation for Sites 6.9.0 | |
| `uikit` | UIkit 3.25.34 | |
| `fomantic` | Fomantic-UI 2.9.4 | Close to Semantic UI, which was not tested. Asks for web fonts (below) |
| `materialize` | Materialize 2.4.0 (`@materializecss`) | |
| `beercss` | Beer CSS 5.0.4 | Asks for web fonts (below) |
| `spectre` | Spectre.css 0.5.9 | |
| `pico` | Pico CSS 2.1.1 | |
| `primer` | Primer CSS 22.3.5 | Fixed to light colours: copy it and change `data-color-mode` for a dark site |
| `govuk` | GOV.UK Frontend 6.6.0 | Asks for web fonts (below); the GDS Transport font may only be used on gov.uk |
| `tailwind` | Tailwind CSS 4.3.5 | Compile it with your own build (below) |
| `daisyui` | daisyUI 5.8.3 | Compile it with your own build (below) |

The [readme there](https://github.com/zyntal-com/CL.WebLogic2/blob/main/samples/ui-kits/README.md) says how to compile the
Tailwind ones and what the web fonts are about. Frameworks made of custom elements (Shoelace, Material Web) need a
[handler](#code-for-the-rest): a kit can only use ordinary elements.

A kit marks up what WebLogic writes. The navigation, cards and tables in your own templates use the framework directly.

## Use a kit

```csharp
builder.AddCodeLogicWebLogic(web =>
{
    web.AddUiKit("ui-kits/bootstrap6.uikit.json");          // a file, relative to the application's folder
    // web.AddUiKit(typeof(Program).Assembly, "MyApp.brand.uikit.json");   // an embedded resource
    // web.AddUiKit(WebUiKitSource.Json(json, "brand"));                   // built in code
});
```

```json
{ "uiKit": "bootstrap6" }
```

Copy the file to the output (`<None Update="ui-kits\*.json" CopyToOutputDirectory="PreserveNewest" />`) and let the
layout load the kit's stylesheets and scripts, before your own so yours win:

```html
{ui_kit}
<link rel="stylesheet" href="{asset:site.css}">
{weblogic_scripts}
```

`uiKit` applies to everything the server and the browser write. One form can use another kit with
`{form:signup kit="plain"}` (a registered kit; its stylesheet is not loaded for you). A theme's
`forms/fields/{type}.html` still wins over the kit.

**When something is wrong.** A kit of the application that is not valid stops startup, and so does a `uiKit` that is not
registered. The message names the file and every wrong field: `form.parts.lable: is not a part (…)`. An asset that is
missing from the theme is logged as an error. When the configured kit disappears while the site runs (its plugin was
unloaded, or a live configuration change named an unknown one), pages use `plain`, the problem is logged once and the
readiness check is *degraded*. A form that names a kit that is not registered uses the site's kit, and that is logged once
too: look there when `kit="..."` seems to do nothing.

## Write a kit

```json
{
  "$schema": "https://raw.githubusercontent.com/zyntal-com/CL.WebLogic2/main/src/CL.WebLogic/UiKits/uikit.schema.json",
  "schemaVersion": 1,
  "name": "brand",
  "extends": "bootstrap6",
  "form": { "parts": { "submit": "btn-solid theme-accent" } }
}
```

The `$schema` line gives completion and checks in most editors; the schema is also in the package
(`schemas/uikit.schema.json`). WebLogic never downloads it.

`extends` starts from another registered kit. Objects merge field by field; lists and the `root` trees below are replaced
as a whole. Without `extends` a part you leave out has no classes, and a toast, overlay, dialog or progress bar you leave
out looks as in `plain`.

### Form parts

A part in `form.parts` is a class list, or an object when the element or an attribute matters:

```json
"help": "form-text",
"help": { "tag": "small", "class": "form-text", "attributes": { "data-tone": "muted" } }
```

| Part | Element |
|---|---|
| `form`, `summary`, `actions` | The form, its error summary, the button row |
| `field` | Around label, control, help and error |
| `label`, `required`, `help`, `error` | The texts of a field; `required` is the `*` |
| `input` | The input, select or textarea |
| `wrap` | *Optional.* Around the input alone |
| `inputGroup`, `inputGroupText` | A field with a prefix or suffix; `prefix` and `suffix` are `inputGroupText` when left out |
| `check`, `checkInput`, `checkLabel` | One checkbox, switch or radio button: the element around it, the input, the label |
| `checkMark` | *Optional.* An empty element right after that input, for frameworks that draw the box or switch with it |
| `checkText` | *Optional.* Around the text in that label |
| `content` | *Optional.* Around label, help and error of a single checkbox or switch |
| `group`, `legend`, `options` | A list of choices; `options` is an optional element around the choices |
| `repeater`, `repeaterItem` | A repeater (as `group` when left out) and its items |
| `steps`, `step`, `stepCurrent`, `stepDone` | Wizard steps; `stepText`, `stepTextCurrent`, `stepTextDone` are optional elements around the title |
| `submit`, `secondary`, `back`, `add`, `remove` | Buttons; the last three are `secondary` when left out |

`null` leaves out an optional element (also `check` and `required`). `form.invalid` is the class of an invalid input and
`form.invalidField` a class for the field around it.

`form.types` holds what differs per field type (`text`, `select`, `range`, `color`, `checkbox`, `switch`, `radio`, …). `switch`
follows `checkbox`, `multiSelect` follows `select`, and `richText` follows `textArea`:

```json
"types": {
  "range":  { "valueVariable": "--bs-range-fill", "parts": { "wrap": "form-range", "input": "form-range-input" } },
  "switch": { "parts": { "check": null, "wrap": "switch", "checkInput": { "class": "", "attributes": { "switch": true } } } }
}
```

A colour field is an `<input type="color">`. To give it a picker of your own, mark an element around it for one of
the kit's scripts:

```json
"color": { "parts": { "wrap": { "class": "swatches", "attributes": { "data-ui": "swatches" } }, "input": "input-color" } }
```

The order of the elements, for all fields or per type:

| Setting | Values (first is the default) |
|---|---|
| `labelPosition` | `before`, `after` the control |
| `checkLabelPosition` | `after`, `before`, `around` the input |
| `helpPosition` | `after`, `before` the control (in a list of choices: between legend and choices) |
| `errorPosition` | `last` in the field, `after-control`, `before-control` |
| `requiredMarker` | `*` |
| `valueVariable` | A CSS custom property the client keeps at a slider's position (0 to 1) |
| `actionsOrder` (only `form`) | `back-first`, `submit-first` |

### Toasts, overlays and the confirm dialog

These are trees of elements the browser builds. A `slot` marks where a text or button goes:

```json
"ui": {
  "variants": { "success": "theme-success", "danger": "theme-danger" },
  "toast": {
    "container": "toast-container position-fixed bottom-0 end-0 p-5",
    "openClass": "show",
    "closeDelay": 150,
    "root": {
      "class": "toast", "variant": true,
      "children": [
        { "class": "toast-body", "slot": "message" },
        { "tag": "button", "class": "btn-close", "slot": "close" }
      ]
    }
  }
}
```

| Tree | Slots |
|---|---|
| `toast` | `message`, optional `close` |
| `overlay` | `title`, `message`, optional `close` |
| `confirm` | `message`, `confirm`, `cancel`, optional `title`; its root is a `dialog` |

- `variant: true` marks the element that gets the variant's class, from the tree's own `variants` or the common ones.
- `openClass` is added once the element is in the page. Closing removes it, adds `closingClass` and takes the element
  away after `closeDelay` milliseconds. `openRootClass` (`confirm`) goes on `<html>` while the dialog is open.
- `autocomplete` (`list`, `option`, `openClass`, `activeClass`, `disabledClass`), `progress` (`bar`, `active`, `done`, `failed`) and `save`
  (`saving`, `saved`, `failed`) are classes only.

`layout` has the classes of `widget`, `widgetArea`, `dashboard` and `dashboardZone`.

### Assets

```json
"assets": {
  "styles": ["vendor/bootstrap/6.0.0-alpha.2/bootstrap.min.css"],
  "scripts": [{ "path": "brand-ui.js", "type": "module" }]
}
```

Theme asset paths, or `name:path` for a [plugin's file](plugins.md). `{ui_kit}` writes them with a fingerprint, and
scripts with the CSP nonce. Scripts are `module` or `classic` (deferred). WebLogic needs none of a framework's scripts;
list them only for components you use yourself.

### What a kit cannot do

A kit is data. Elements come from a short list, attributes are `role`, `switch` and `data-*`, and there is no markup, no
event handler, no style and no URL outside the site. The library writes ids, names, `aria-*`, `data-wl-*` and the
security fields itself, and where it needs a `role` its own wins. A kit may set a framework's own `data-*` attributes, which can start behaviour in that
framework's script when your page loads it.

## Code for the rest

When a file is not enough, a handler writes single parts and leaves everything else standard.

On the server, per kit:

```csharp
web.AddUiKitHandler<BrandHandler>();

public sealed class BrandHandler : IWebUiKitHandler
{
    public string Kit => "brand";     // also for kits that extend it

    public ValueTask<string?> RenderAsync(WebFormPart part, WebFormPartContext context, CancellationToken ct) =>
        new(part == WebFormPart.Help && context.Field?.Type == WebFieldType.Password
            ? context.Standard + "<div class=\"strength\" data-wl-module=\"strength\"></div>"
            : null);                  // null: the handler of the kit it extends, then the standard markup
}
```

The output is written as it is: encode values with `WebUtility.HtmlEncode`. Keep the ids, names, `aria-*` and `data-wl-*`
of `context.Standard` when you replace it.

In a `forms/fields/checkbox.html` of your theme, `control` is always the input with its label, never the help or error,
whatever elements the kit puts around them.

In the browser:

```js
(globalThis.WebLogicPending ??= []).push((wl) => {
  wl.ui.use({
    toast(message, variant, options) {
      // Show it your way. `this` is the UI with everything you do not replace; wl.ui.standard is the original.
      return wl.ui.standard.toast(message, variant, { ...options, duration: 8000 });
    }
  }, 'brand');                        // leave the name out for every kit
});
```

A handler can also be an instance of a class. Load it from the layout or the kit's `scripts`. Methods: `toast`, `overlay`, `confirm`, `showErrors`, `fieldError`,
`clearErrors`, `progressStart`, `progressDone`, `announce`. A `confirm` of your own gets `options.signal`: close your dialog
when it aborts, because the page behind it is being replaced and the answer is already "no".

## Kits from plugins

```csharp
public Task ContributeAsync(WebContributionBuilder b, CancellationToken ct)
{
    b.MapUiKit(WebUiKitSource.Resource(typeof(MyPlugin).Assembly, "MyPlugin.brand.uikit.json"));
    b.MapUiKitHandler(new BrandHandler());
    return Task.CompletedTask;
}
```

They are removed when the plugin unloads. A name that is already used is refused, so a plugin cannot replace a kit of the
application, and a plugin may add handlers only to its own kits. A kit that extends another plugin's kit is unavailable
while that plugin is unloaded, and is built again when it returns. A plugin kit that is not valid fails that plugin, not the
site, unless it is the configured kit. A script that already runs in an open page stays until the page is loaded again.

## Notes on the Bootstrap 6 sample

- It is checked against the 6.0.0-alpha.2 stylesheet. Bootstrap 6 is an alpha: check the kit again when you update.
- Bootstrap 6 follows the visitor's colour scheme by itself but draws the light arrow of selects only below
  `data-bs-theme="dark"`. Set that attribute on `<html>` when your site is dark.
- Spacing keys mean other sizes than in 5: `mb-5` is `1rem`, as `mb-3` was.
