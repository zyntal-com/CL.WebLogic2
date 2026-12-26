# Sample UI kits

Ready [UI kits](../../docs/guides/ui-kits.md) for WebLogic. They are ordinary files, not part of the library or its packages:
copy the one you need into your project, register it with `web.AddUiKit("ui-kits/<name>.uikit.json")`, set `"uiKit"` in the
configuration and change it as you like.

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

`vendor/` has the stylesheet each kit was tested with. Copy the framework's folder to `vendor/` in your theme's assets, or use
your own copy and change `assets.styles` in the kit. No kit needs a framework's script.

**Tailwind and daisyUI** have no ready stylesheet: Tailwind writes only the classes it finds. Give your build the kit file and
let `assets.styles` point at the result:

```css
@import "tailwindcss";
@plugin "daisyui";                               /* only for the daisyui kit */
@source "../ui-kits/tailwind.uikit.json";        /* or daisyui.uikit.json */
```

The files in `vendor/tailwind` and `vendor/daisyui` were compiled from the kits alone, for the tests.

**Web fonts.** The stylesheets of Fomantic, Beer CSS and GOV.UK ask for font files that are not included here, or that the
default Content-Security-Policy refuses. The kits work without them; the browser console shows the missing files. Add the
fonts from the npm package, or remove the `@font-face` rules from your copy.

**Every kit is tested:** each class exists in the framework's stylesheet, and forms, errors, wizard, toast, overlay, dialog and
instant save run in headless Chrome without console or CSP errors other than those fonts.
