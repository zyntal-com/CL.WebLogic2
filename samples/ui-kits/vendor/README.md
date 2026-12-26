# Stylesheets for the sample UI kits

Unchanged copies, so the kits can be tried and tested against the real thing. They are not part of any NuGet package. Each
folder has the framework's own licence (all MIT; Bootstrap 6 has it in its version folder). To use a kit, copy its folder to `vendor/` in your theme's assets, or use
your own copy and change the path in the kit's `assets.styles`. Scripts, fonts and icons of the frameworks are not included.

| File | npm package | Path in it | SHA-256 (start) |
|---|---|---|---|
| `beercss/beer.min.css` | beercss@5.0.4 | `dist/cdn/beer.min.css` | c39a6089458bc075 |
| `bootstrap4/bootstrap.min.css` | bootstrap@4.6.2 | `dist/css/bootstrap.min.css` | f886516f3d41e9e7 |
| `bulma/bulma.min.css` | bulma@1.0.4 | `css/bulma.min.css` | 67fa26df1ca9e95d |
| `fomantic/semantic.min.css` | fomantic-ui-css@2.9.4 | `semantic.min.css` | c65a775db5c25657 |
| `foundation/foundation.min.css` | foundation-sites@6.9.0 | `dist/css/foundation.min.css` | c500decbe33468e5 |
| `govuk/govuk-frontend.min.css` | govuk-frontend@6.6.0 | `dist/govuk/govuk-frontend.min.css` | cda09c60ce00d90a |
| `halfmoon/halfmoon.min.css` | halfmoon@2.0.2 | `css/halfmoon.min.css` | 463785cdccdeb991 |
| `materialize/materialize.min.css` | @materializecss/materialize@2.4.0 | `dist/css/materialize.min.css` | 8cb7d8fc1898c89e |
| `pico/pico.min.css` | @picocss/pico@2.1.1 | `css/pico.min.css` | fbc9a63fc9fc9f72 |
| `primer/primer.css` | @primer/css@22.3.5 | `dist/primer.css` | b53df0392dcf0b97 |
| `spectre/spectre.min.css` | spectre.css@0.5.9 | `dist/spectre.min.css` | beb6e5817e7f1f16 |
| `tabler/tabler.min.css` | @tabler/core@1.8.6 | `dist/css/tabler.min.css` | cff61f9ab4757ffd |
| `uikit/uikit.min.css` | uikit@3.25.34 | `dist/css/uikit.min.css` | c43b58a246d26b96 |
| `bootstrap/6.0.0-alpha.2/bootstrap.min.css` | bootstrap@6.0.0-alpha.2 | `dist/css/bootstrap.min.css` | d0120ad0f5c4dbe2 |

`tailwind/tailwind.css` and `daisyui/daisyui.css` are compiled, not copied: `@tailwindcss/cli` 4.3.5 with `--minify`, the kit
file as the only `@source`, and the `daisyui` 5.8.3 plugin for the second. Compile them again after changing those kits, or
the class test fails.
