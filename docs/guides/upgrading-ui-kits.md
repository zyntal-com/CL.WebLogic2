# Upgrading to UI kits (5.2)

WebLogic 5.2 no longer contains code for any CSS framework. What `bootstrap5` was in 5.1 is now a [UI kit](ui-kits.md): a
file in your application. This page lists everything that breaks and what to do.

## If your site uses Bootstrap 5

Forms used Bootstrap 5 markup unless you chose otherwise, so this is most sites that render `{form:…}`.

**Expect your toasts and overlays to change.** In 5.1 there were two settings with different defaults: forms were Bootstrap 5,
but `client.uiAdapter` was `plain`. Unless you had set that to `bootstrap5`, your site showed WebLogic's own toasts and
overlays (`wl-toast`, `wl-overlay`) and the browser's own confirm box. With the `bootstrap5` kit all of them have Bootstrap's
classes and look. CSS, scripts and tests that look for the `wl-toast` or `wl-overlay` classes stop matching. To keep the old
look, copy the `toast` and `overlay` objects of the
[plain kit](https://github.com/zyntal-com/CL.WebLogic2/blob/main/src/CL.WebLogic/UiKits/Kits/plain.uikit.json) into your kit
file.

1. Copy [`samples/ui-kits/bootstrap5.uikit.json`](https://github.com/zyntal-com/CL.WebLogic2/blob/main/samples/ui-kits/bootstrap5.uikit.json)
   to `ui-kits/` in your project and to the output:

   ```xml
   <None Update="ui-kits\*.json" CopyToOutputDirectory="PreserveNewest" CopyToPublishDirectory="PreserveNewest" />
   ```

2. Register it: `web.AddUiKit("ui-kits/bootstrap5.uikit.json");`
3. In `config.weblogic.json` (in `Libraries/CL.WebLogic` below the framework folder) set the top-level
   `"uiKit": "bootstrap5"` and delete the key `renderer` from `forms` and `uiAdapter` from `client`:

   ```json
   // before
   { "forms": { "renderer": "bootstrap5", "honeypot": true }, "client": { "uiAdapter": "plain" } }
   // after
   { "uiKit": "bootstrap5", "forms": { "honeypot": true } }
   ```

   Look for the two keys in your code as well: an app that writes defaults into this file at startup puts them back.
4. Your layout can keep its own `<link>` to Bootstrap. If you use `{ui_kit}` instead, remove that link and set the path in
   the kit's `assets.styles` to where your theme has the file.

The form markup is the same as in 5.1, byte for byte; a test compares every field type, errors, wizards and repeaters.

If your theme is compiled at build time (`WebLogicCompileTheme`), update the `CodeLogic.WebLogic.TemplateCompiler` tool
together with the package and build again. Templates compiled by the 5.1 tool are ignored: the site works, but compiles them
when it runs, and logs a warning for each assembly that has them.

## If your site uses the plain look

Delete `forms.renderer` and `client.uiAdapter` from the configuration file, and from code that writes it. `plain` is the default now, and its form markup has
not changed.

## Breaking changes

| 5.1 | 5.2 |
|---|---|
| `forms.renderer`, `client.uiAdapter` | One setting, `uiKit`. Startup fails while an old key has a value, and names it. CodeLogic writes defaults into the file, so **most existing files have both keys** |
| No setting: Bootstrap 5 forms, plain toasts | No setting: `plain` for both |
| `client.uiAdapter: "none"` | Register a browser handler with `WebLogic.ui.use(...)`; nothing has to be turned off |
| `{form:id renderer="x"}` | `{form:id kit="x"}`. The old attribute throws, naming the new one |
| `WebFormRenderOptions.Renderer` | `Kit` |
| `IWebFormRenderer`, `web.AddFormRenderer<T>()`, `Bootstrap5FormRenderer`, `PlainFormRenderer`, `FormCssClasses` | A kit file for classes and structure, and `IWebUiKitHandler` with `web.AddUiKitHandler<T>()` for markup. `WebFormPart.Form` replaces a whole form |
| Subclassing `WebFormRenderer` | It is sealed; use a handler |
| `new WebFormRendererServices(…)` | Takes the `WebUiKitRegistry` as well |
| `weblogic.bootstrap5.js` / `.esm.js` | Gone. The kit travels in the page's configuration block |
| `WebLogic.ui.setAdapter({…})` | `WebLogic.ui.use({…}, kit?)`: the same methods, plus `confirm`. `ui.adapter` is `ui.standard` |
| A `WebLogicPending` callback that throws stopped the client | It is logged, and everything else starts |
| `invalidClass`, `errorClass`, `summaryClass` on an adapter | `form.invalid` and the parts `error` and `summary` of the kit |

| `new ThemeTemplateLoader(…)`, `new ClientScriptProvider(…)`, `new WebLogicHealthCheck(…)`, `WebFormSchema.Build(…)` | New optional parameters: recompile what calls them |
| `WebFieldType` | New member `Switch`: check a `switch` over it in your code |
| `{ui_kit}` in a template was plain text | It writes the kit's stylesheets and scripts |

### Changed behaviour

- **A box that must be ticked is enforced.** `[Range(typeof(bool), "true", "true")]` was never checked for an unticked box,
  so the form was accepted. It is required now, marked with `*` and checked in the browser too. Other validation attributes
  on a checkbox also run when it is not ticked.
- **A question from `data-wl-confirm` ends with "no"** when the visitor goes to another page while it is open.
- **The `error` variant is `danger`** in class names: `wl-toast--error` is `wl-toast--danger`, and the same for overlays.

- **`data-wl-confirm` opens the kit's dialog** instead of the browser's `confirm()`. `WebLogic.widgets.action()` therefore
  waits for the answer, and the page goes on behind the dialog: the action still runs when a refresh replaced its button
  meanwhile. Tests that accept the browser dialog must click the dialog's button.
- **Errors the browser adds go where the server puts them** (last in the field in the Bootstrap 5 kit). Before, the
  Bootstrap adapter put them right after the input, which for a checkbox was between the box and its label.
  In a form you wrote by hand, without `data-wl-field` around the input, they still follow the input. If the input is in
  an input group, put `data-wl-control` on the group so the error goes after it.
- **Toast and progress elements** are found by `data-wl-toasts` and `data-wl-progress`. The classes `wl-bs-toasts` and
  `wl-bs-overlay` are gone.
- **Wizard steps keep the page's options.** `class`, `submit`, `action` and `kit` of `{form:…}` now apply to every step.
  Before, they were lost after the first one.
- **The client starts at `DOMContentLoaded`**, after the page's deferred and module scripts, so a handler loaded later in
  the page also shows the first toast.
- **`aria-busy` is `"true"`** on a busy element (it was empty). Change `[aria-busy=""]` in your CSS to
  `[aria-busy="true"]`.
- Cached pages keep the markup of the old kit until they expire or are evicted. Evict them when you change `uiKit`.

## Custom renderer: before and after

```csharp
// 5.1
public sealed class BrandRenderer(WebFormRendererServices s) : WebFormRenderer(s, new FormCssClasses { Input = "brand-input" })
{
    public override string Name => "brand";
}
web.AddFormRenderer<BrandRenderer>();
```

```csharp
// 5.2
web.AddUiKit(WebUiKitSource.Json("""
    { "schemaVersion": 1, "name": "brand", "form": { "parts": { "input": "brand-input" } } }
    """, "brand"));
```
