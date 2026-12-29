# Templates and themes

A theme is a folder of HTML templates and static assets. Templates use a small brace syntax that is
parsed once, compiled to delegates and cached. Every value is **encoded for the place it is written**
(text, attribute, URL, script string, CSS), and contexts that cannot be made safe are rejected when
the template is parsed, not at runtime.

## Layout

```
theme/
  layouts/main.html        {renderbody}, {renderhead}, {rendersection:name}
  templates/...            pages (WebResult.Page("templates/home"))
  partials/...             {partial:partials/nav}
  widgets/...              widget templates
  forms/fields/{type}.html optional field overrides
  errors/404.html, errors/error.html   themed error pages
  errors/suspended.html    page for suspended accounts (WebResult.AccountSuspended)
  assets/...               served at /assets/... (extension allowlist)
```

The allowlist is `theme.allowedAssetExtensions` (it includes `.vtt`, served as `text/vtt`, for captions). A saved
configuration keeps its own list, so add new extensions there yourself.

Error pages get the model `status_code`, `reason`, `trace_id`, `page_title`, `wait` and, in Development only,
`error_message`. `wait` is the number of seconds in the response's `Retry-After` header (a 429 from a rate limit has
one), and empty otherwise: `{if:model:wait}Try again in {model:wait} seconds.{/if}`

Templates, layouts, partials and dotfiles are never served as assets; requests that escape the theme
folder get a 404. `{asset:site.css}` writes a fingerprinted URL served with an immutable cache header;
`{asset:plugin-name:css/admin.css}` points at a plugin's embedded file ([Plugins](plugins.md)). With
`theme.assetsBaseUrl` set, theme assets point at a copy on a CDN ([Caching](caching.md#static-files)).

A page template picks its layout with `{layout:...}`. Pages without one get their route group's
default layout, if it has one: `b.MapGroup("/admin").WithLayout("admin/layout")`.

## Syntax

| Syntax | Meaning |
|---|---|
| `{model:title}` | A value from the page model (property names are case-insensitive; nested: `model:author.name`) |
| `{page:...}`, `{query:q}`, `{route:slug}`, `{user:name}` | Page meta, query string, route values, the signed-in user |
| `{model:title\|upper\|truncate:60}` | Filters, chained left to right |
| `{if:model:items}...{else}...{/if}` | Truthiness; comparisons: `{if:model:count gt 0}` (`eq ne gt gte lt lte`) |
| `{if:auth}`, `{ifnot:...}...{/ifnot}` | Signed in / negation. `{ifnot}` closes with `{/ifnot}` and may have `{elseif:}` and `{else}` |
| `{if:auth and model:stock gt 0}`, `{if:group:admin or permission:posts.edit}`, `{if:not model:hidden}` | Combined conditions: `not` binds tightest, then `and`, then `or`; no parentheses. Quoted values may contain spaces (`eq 'a b'`) |
| `{extends:templates/base}`, `{block:name}…{/block}`, `{parent}` | Template inheritance (below) |
| `{theme:primaryColor}`, `{theme_css}` | Theme settings (below) |
| `{foreach:model:posts as p}{p:title}{empty}...{/foreach}` | Loops (`{empty}` is written when there are no items; `{p}` or `{item}` is the item itself); `{loop:index}`, `{loop:first}`, `{loop:last}`. The alias can't be a directive or scope word (`t`, `section`, `item`, `loop`, `model`…): those already mean something before `:`, so the parser refuses them |
| `{switch:model:status}{case:draft}...{default}...{/switch}` | Switch |
| `{layout:layouts/main}` | First line of a page: render inside a layout |
| `{section:scripts}...{/section}` / `{rendersection:scripts}` | Named sections |
| `{partial:partials/card title="New" post=p}` | Include, with arguments ([Partials](#partials)); relative to the current template unless it starts with `/` |
| `{form:contact}` | A registered form ([Forms](forms.md)) |
| `{widget:name}`, `{widgetarea:sidebar}` | Widgets ([Widgets](widgets-dashboards.md)) |
| `{t:key}` | Localized text (`IWebTextLocalizer`, see [Localization](localization.md)); encoded like any value |
| `{csrf}`, `{csrf_token}`, `{csrf_meta}` | CSRF field, raw token, meta tag |
| `{nonce}` | The CSP nonce (added automatically to static `<script>` and `<style>` tags) |
| `{renderhead}` | Title, meta, canonical, Open Graph, JSON-LD from `WebPageMeta` |
| `{ui_kit}` | The stylesheets and scripts of the site's [UI kit](ui-kits.md) |
| `{weblogic_scripts}` | The client bundle and its config, with the nonce |
| `{raw:model:html}` | Write without encoding. Prefer `WebHtml` values or `\|sanitize` |
| `{verbatim}...{/verbatim}` | Literal braces |

An unknown scope word stays literal text, so inline CSS like `{color:red}` is left alone. So does anything
longer than 512 characters between `{` and `}`: real directives are short.

Directives that write markup (`{partial}`, `{rendersection}`, `{renderbody}`, `{renderhead}`, `{widget}`,
`{widgetarea}`, `{form}`, `{csrf}`, `{csrf_meta}`, `{ui_kit}`, `{weblogic_scripts}`, `{theme_css}`, `{parent}`) and block
boundaries (`{block}`, `{section}` and their ends) must be in element text: not in a tag or attribute, an HTML
comment, or the text of `<script>`, `<style>`, `<textarea>`, `<title>` and similar elements. A partial or section
is parsed as element text, so placing it anywhere else is a parse error rather than a value encoded for the wrong
context.

### Branches and loops

Each branch of an `{if}` / `{elseif}` / `{else}` and each `{case}` / `{default}` is checked from the place the
block starts. Branches may end in different places (`<input {if:model:on}checked{/if} value="{model:v}">` is
fine) as long as they agree again before the next value or directive. A value written while they still disagree
is a parse error, for example `<a {if:model:link}href{else}title{/if}="{model:url}">`, where the value would be a
URL on one branch and plain text on the other. A `{foreach}` body runs any number of times, so it must end in the
same context it starts in (close every tag, attribute and comment it opens).

## Partials

A partial is a piece of a template in its own file: `{partial:partials/badge}`. It sees the same `{model:...}`,
globals and request values as the template that includes it, and takes arguments that it reads with `{param:name}`.
Its own `{layout:}` is ignored. The examples below all use this model:

<!-- example: model -->
```json
{ "title": "Hotel", "currency": "EUR",
  "rooms": [ { "name": "Blue", "price": 120, "free": true,  "view": { "floor": 2 } },
             { "name": "Red",  "price": 90,  "free": false, "view": { "floor": 1 } } ] }
```

### Arguments

An argument is `name="text"` (quoted, plain text) or `name=selector` (not quoted: a value such as `model:title`,
`query:q`, `item:price` or `loop:index`).

<!-- example: partials/badge -->
```html
<span class="{param:tone}">{param:text}</span>
```

<!-- example: page -->
```html
{partial:partials/badge tone="green" text=model:title}
```

<!-- example: output -->
```html
<span class="green">Hotel</span>
```

Nothing inside quotes is looked up, so `text="{model:title}"` is refused: write `text=model:title`. An argument
has no filters (`text=model:title|upper` is refused); filter where the partial writes the value,
`{param:text|upper}`. Numbers and `true` need quotes too. Without them they are read as model names, and the
argument is empty:

<!-- example: partials/cols -->
```html
[{param:quoted}][{param:bare}]
```

<!-- example: page -->
```html
{partial:partials/cols quoted="3" bare=3}
```

<!-- example: output -->
```html
[3][]
```

### Objects and dot paths

An argument can be a whole object. The partial walks into it with dots, and a list takes an index
(`model:rooms.0`):

<!-- example: partials/where -->
```html
<p>{param:room.name}, floor {param:room.view.floor}</p>
```

<!-- example: page -->
```html
{partial:partials/where room=model:rooms.0}
```

<!-- example: output -->
```html
<p>Blue, floor 2</p>
```

### Loops

A partial included inside a `{foreach}` reads the current item with `{item:...}` and the loop with `{loop:...}`:

<!-- example: partials/row -->
```html
<li>{loop:number}. {item:name}, {item:price} {model:currency}</li>
```

<!-- example: page -->
```html
<ul>{foreach:model:rooms}{partial:partials/row}{/foreach}</ul>
```

<!-- example: output -->
```html
<ul><li>1. Blue, 120 EUR</li><li>2. Red, 90 EUR</li></ul>
```

The alias of the loop does **not** reach into the partial, because a partial is read on its own. `{r:name}` there is
not a tag and is printed as written:

<!-- example: partials/alias -->
```html
[{r:name}]
```

<!-- example: page -->
```html
{foreach:model:rooms as r}{partial:partials/alias}{/foreach}
```

<!-- example: output -->
```html
[{r:name}][{r:name}]
```

### Passing the whole item

Pass the item as an argument when the partial should not depend on being in a loop. In the loop's template the
alias on its own is the item (`room=r`, the same as `room=r:`), and so is `item` (`room=item`, `room=item:`):

<!-- example: partials/card -->
```html
<li>{param:room.name}{if:param:room.free} (free){/if}</li>
```

<!-- example: page -->
```html
<ul>{foreach:model:rooms as r}{partial:partials/card room=r}{/foreach}</ul>
```

<!-- example: output -->
```html
<ul><li>Blue (free)</li><li>Red</li></ul>
```

The same holds in conditions (`{if:r}`), `{switch:r}` and nested loops (`{foreach:r as part}`). A model value with
the alias's name is still reachable as `model:r` (in `{empty}`, where there is no item, the plain name is that
value again). In an argument or condition a bare `item` means a model value called `item`
when there is one (`{item}` written as a value is always the loop item).
In a comparison, the right side is text unless it has a scope: `{if:model:name eq r:}` compares with the item,
`eq r` with the letter r.

Parameters are not passed on: a partial included by a partial gets only its own arguments.

<!-- example: partials/outer -->
```html
{param:name} [{partial:partials/inner}] [{partial:partials/inner name=param:name}]
```

<!-- example: partials/inner -->
```html
{param:name}
```

<!-- example: page -->
```html
{partial:partials/outer name="Ann"}
```

<!-- example: output -->
```html
Ann [] [Ann]
```

## Closing tags and common mistakes

| Opens | Closes | Between |
|---|---|---|
| `{if:...}` | `{/if}` | `{elseif:...}`, then `{else}` last |
| `{ifnot:...}` | `{/ifnot}` | `{elseif:...}`, `{else}` |
| `{foreach:...}` | `{/foreach}` | `{empty}` |
| `{switch:...}` | `{/switch}` | `{case:value}`, `{default}`; `{/case}` and `{/default}` are optional |
| `{section:name}` | `{/section}` | |
| `{block:name}` | `{/block}` | `{parent}` |
| `{verbatim}` | `{/verbatim}` | |

An error names the tag that was left open and its line. For this `templates/rooms.html`:

<!-- example: broken -->
```html
<ul>
{foreach:model:rooms as r}
<li>{r:name}</li>
</ul>
```

<!-- example: message -->
```text
templates/rooms.html(2,1): Missing {/foreach}: {foreach:model:rooms as r} on line 2 is never closed.
```

These are refused when the template is loaded:

<!-- example: refused -->
| Refused | Write |
|---|---|
| `{if:auth}a{else if:model:title}b{/if}` | `{if:auth}a{elseif:model:title}b{/if}` |
| `{if:auth}a{else }b{/if}` | `{if:auth}a{else}b{/if}` |
| `{if:auth}a{/ if}` | `{if:auth}a{/if}` |
| `{if:auth}a{/fi}` | `{if:auth}a{/if}` |
| `{ifnot:auth}a{/if}` | `{ifnot:auth}a{/ifnot}` |
| `{if:auth}a{else}b{else}c{/if}` | `{if:auth}a{else}b{/if}` |
| `{if:model:title == 'Hotel'}a{/if}` | `{if:model:title eq 'Hotel'}a{/if}` |
| `{if:model:title && auth}a{/if}` | `{if:model:title and auth}a{/if}` |
| `{if:model:rooms\|length gt 1}a{/if}` | `{if:model:rooms.count gt 1}a{/if}` |
| `{partial:partials/badge text="{model:title}"}` | `{partial:partials/badge text=model:title}` |
| `{partial:partials/badge text=model:title\|upper}` | `{partial:partials/badge text=model:title}` |
| `<p>Hi</p>{layout:layouts/main}` | `{layout:layouts/main}<p>Hi</p>` |

A `{partial}`, `{if}`, `{foreach}`, `{switch}`, `{widget}` or `{form}` tag must also end on the line it starts on.

Other braces that are not a tag stay as text, so CSS and JavaScript need no escaping. That also means these are
printed as written, so look for braces on the rendered page:

<!-- example: literal -->
| Printed as written | Why |
|---|---|
| `{modle:title}` | Unknown scope |
| `{model.title}` | The scope is followed by `:`, not a dot |
| `{ model:title}` | No space after `{` |
| `{model :title}` | No space before `:` |

And these give nothing, or the value unchanged, with no error: a name the model does not have (`{model:titel}`), an
unknown `{loop:...}` key, `{r.name}` inside a condition or argument (write `r:name`), an unknown filter (the value
passes through), and text between `{case}` blocks. `{model:...}` inside an HTML comment is still filled in, so a
comment does not switch a tag off; remove it, or wrap it in `{verbatim}`.

## Encoding contexts

The parser tracks where each value lands:

| Where | Encoding |
|---|---|
| Text | HTML-encoded |
| `<textarea>`, `<title>`, `<noscript>`, `<xmp>`, `<iframe>` text | HTML-encoded (these elements end only at their own end tag: `<textarea><!--</textarea>` does not open a comment) |
| HTML comment | HTML-encoded, and `-` is encoded too so the value cannot end the comment. `<!-->`, `<!--->` and `--!>` end a comment, as in browsers |
| Attribute value | Attribute-encoded |
| `href`, `src`, `action`, ... | Attribute-encoded, and URL schemes other than `http`, `https`, `mailto`, `tel` and relative are replaced by `about:blank#blocked`. A value written right after a `/` or `\` in the URL (`src="/{model:file}.js"`) that starts with another slash gets that slash percent-encoded, so it cannot form `//other-host` |
| `<meta content>` (unless a `name`, `property` or `itemprop` attribute comes first), SVG `<set>` / `<animate…>` `to`, `from`, `values`, `by` | Treated as URLs: `http-equiv="refresh"` content and animated `href` values are scheme-checked |
| `<img src>` | As above, and base64 raster `data:image/png\|jpeg\|gif\|webp` URLs are kept (e.g. a two-factor QR code from `QrCodeDataUri`); SVG and other `data:` URLs are blocked |
| `style` attribute | CSS-encoded |
| Event handler attributes (`on*`), `srcdoc` | Rejected at parse time |
| Unquoted attribute values, inside a tag name or between attributes | Rejected at parse time |
| `<script>` | Only `\|json`, or `\|js` inside a `'…'` or `"…"` JS string; values inside a `` `…` `` template literal and anything else are parse errors |
| `<style>` | Only `\|css` |

Values of type `WebHtml` (rendered Markdown, sanitized HTML, forms, widgets) are written as-is in text
context. Everything else is a string and gets encoded.

## Filters

Text: `upper`, `lower`, `capitalize`, `trim`, `truncate:n`, `replace:a:b`, `prefix:x`, `suffix:x`,
`default:x`, `slug`, `wordcount`, `length`/`count`, `join:sep`, `reverse`.
Numbers and dates: `number`, `round:n`, `percent`, `abbreviate` (1.2k), `filesize`, `date:format`,
`timeago`, `format:fmt`.
Markup and contexts: `markdown`, `markdown_ugc`, `sanitize`, `nl2br` (encodes first), `attr`, `url`/`urlencode`,
`js`, `json`, `css`.

Add your own with `web.AddTemplateFilter<T>()` (`ITemplateFilter`). Return `WebHtml` only when the
filter itself guarantees safe markup.

## Markdown and sanitizing

`|markdown` uses WebLogic's own CommonMark-subset renderer: raw HTML is encoded, link and image URLs
go through the scheme policy, and pathological input is bounded. It is meant for content your own authors write
(`web.UseMarkdownOptions(...)` configures it). For Markdown written by visitors (comments, profiles, forum posts)
use `|markdown_ugc`: links get `rel="nofollow ugc noopener noreferrer"` and images are written as their alt text,
so user content cannot load tracking pixels or third-party images. `|sanitize` runs an allowlist
sanitizer on WebLogic's own HTML tokenizer (`web.UseSanitizerOptions(...)` to change the allowlist).
Use it for rich-text form fields and any stored HTML. `class` attributes are dropped except class names with an
allowed prefix (`AllowedClassPrefixes`, `language-` by default), so user HTML cannot use the site's CSS classes.

Styles and embeds are off by default. Turn on only what your editor produces:

```csharp
web.UseSanitizerOptions(new WebHtmlSanitizerOptions
{
    AllowedStyleProperties = new Dictionary<string, Func<string, bool>>(StringComparer.OrdinalIgnoreCase)
    {
        ["width"] = WebCssValues.Percentage,                         // image resize
        ["color"] = WebCssValues.Color,
        ["text-align"] = WebCssValues.OneOf("left", "center", "right")
    },
    AllowedFrameSources = [new WebFrameSource("www.youtube-nocookie.com", "/embed/")]
});
```

The `style` attribute is rebuilt from allowed declarations (no `url()`, comments, escapes or
non-colour functions); a kept iframe gets a fixed `sandbox`, `allow` and referrer policy. Allowed frame
hosts also need `security.headers.frameSources`. The default sandbox has both `allow-scripts` and
`allow-same-origin` (video players need them), so list only other sites: a page from this site (or one
serving user uploads) framed that way could lift its own sandbox.

## Template inheritance

A template can start with `{extends:path}` and replace named blocks of the template it extends:

```html
<!-- templates/base.html -->
{layout:layouts/main}
<header>{block:header}<h1>{model:title}</h1>{/block}</header>
<main>{block:main}{/block}</main>

<!-- templates/product.html -->
{extends:templates/base}
{block:header}{parent}<p class="lead">{model:summary}</p>{/block}
{block:main}<div>{model:body}</div>{/block}
```

- A template that extends another contains only `{block}` and `{section}` definitions at the top level; it takes
  its layout from the template it extends. Chains can be up to 10 templates long.
- `{parent}` inside a replacing block writes the content it replaces. Blocks nested in a block keep their names,
  so a template further down the chain can still replace them.
- `{block}` sits at the top level or inside another block (not inside `foreach`, `if`, `switch` or `section`),
  in element text, and must end in element text: a replacing block is checked in the same context it lands in.
- A block that replaces nothing (a typo, or a block the parent removed) is an error, as are cycles and missing
  templates. `WebThemeChecker` finds them before deploy.
- Inheritance is resolved when a template is loaded; the result is an ordinary template for every engine
  (including build-time compiled themes), and a change to any template of the chain recompiles it.

## Derived themes

A theme folder can name a parent theme in `theme.json`; its templates, assets and texts are looked up in the theme
first, then in each parent:

```
themes/
  base/   theme.json   templates/  layouts/  partials/  assets/  locales/
  shop/   theme.json   templates/home.html  assets/site.css
```

```json
// themes/shop/theme.json
{ "name": "Shop", "parent": "base" }
```

With `theme.localPath: "themes/shop"` the site uses `shop`, falling back to `base` for everything `shop` does not
have. `{extends:parent}` in `themes/shop/templates/home.html` extends `base`'s `templates/home.html`, so a derived
theme overrides one block of a page without copying it (in the lowest theme it extends the plugin's template of
that path). `parent` is the name of a sibling folder; chains are at most 8 themes, and cycles, missing parents
and links are errors. Texts (`locales/{culture}.json`) merge: a derived theme's file only needs the keys it changes.

### Theme settings

A theme declares typed settings in `theme.json`; the site sets them in `theme.settings`:

```json
{ "settings": {
    "primaryColor": { "type": "color", "default": "#0d6efd", "label": "Primary colour" },
    "radius":       { "type": "length", "default": "0.5rem" },
    "headingFont":  { "type": "font", "default": "Inter, system-ui, sans-serif" },
    "logo":         { "type": "url", "default": "/assets/logo.svg" },
    "darkHeader":   { "type": "boolean", "default": false },
    "layout":       { "type": "choice", "default": "wide", "choices": ["wide", "narrow"] } } }
```

- `{theme:logo}` reads a value; `{if:theme:darkHeader}` tests one.
- `{theme_css}` (in `<head>`) writes a nonced `<style>` with the CSS settings as custom properties:
  `:root{--theme-primary-color:#0d6efd;--theme-radius:0.5rem;…}`.
- Types: `color` (hex), `length` (`0`, `12px`, `1.5rem`, `80%`…), `number`, `font` (names and generic families),
  `url` (https or a site path), `text`, `boolean`, `choice`. Each is a strict format, so a value can never break
  out of the style block. A configured value that does not match its type, or a setting the theme does not
  declare, is logged and the default is used. A derived theme can redeclare a parent's setting to change its default.

### Choosing the theme per request

`IWebThemeSelector` picks a theme folder next to the configured one for a request (per tenant or host); the first
selector that names a theme folder (one with a `theme.json`, not a link to another folder) wins. Assets of a
theme other than the configured one are sent `private, no-store`. Pages use that theme with its parents, and fragment cache keys
include it. A selector should depend only on what the output cache varies by (host, tenant), or on the user being
signed in (signed-in responses are never output-cached).

### Previewing a theme

Users with `theme.previewPermission` (`weblogic.theme.preview`) can preview another theme in their own session:
`GET /_weblogic/theme/preview` lists the themes, `POST` with `{"theme":"shop-dark"}` starts the preview, `DELETE`
ends it. A folder with neither a parent nor pages of its own (the theme a UI kit ships its files in) is not offered.
Signing out ends it too. Other visitors keep the configured theme, and previewed pages are never cached
for anyone else.

## Template globals

`ITemplateGlobalsProvider` adds values every template sees (`web.AddTemplateGlobals<T>()`), for example
the site name, the current year or navigation items.

## Theme sources

`theme.source`:

- `local`: a folder (`theme.localPath`).
- `git`: a repository cloned and pulled through CL.GitHelper (`repositoryUrl`, `branch`, `themeSubPath`).
  Private repositories: `gitTokenEnvironmentVariable` (an HTTPS token read from the environment;
  `gitUserName` defaults to `x-access-token`, GitLab wants `oauth2`) or `gitSshKeyPath` (a deploy key,
  with `gitSshPassphraseEnvironmentVariable` if it has a passphrase). `gitToken` exists as a secret
  config field, but prefer the environment. Credentials apply at startup.
- `storage`: a CL.Storage connection (S3, Azure, ...), synced to a local cache.

Templates are re-checked at most every `theme.templateChangeCheckSeconds` (2 s by default; 0 for
immutable production themes). A theme sync (`ThemeSyncService.RefreshAsync`, also run at startup) drops every theme
cache at once, even with 0: templates, `{asset:}` fingerprints, texts and the `theme.json` chain. A cache of your own
that reads theme files can join in by implementing `IWebThemeCache` and being registered as one
(`services.AddSingleton<IWebThemeCache>(...)`). Theme caches compare paths as the platform does (exactly on Linux),
so sibling themes such as `Shop` and `shop` never share entries. Plugins can ship templates as embedded resources
([Plugins](plugins.md)); a theme file with the same path wins.

## Checking a theme

`WebThemeChecker.Check("theme")` checks `theme.json` (parents, settings), parses every template (skipping
`assets/`), resolves every `{extends}` chain and looks up every `{layout:}` and `{partial:}` target, returning what the
engine would refuse, with file, line and column: syntax errors, inline `on*` handlers, unquoted attribute values, script values without `|json`, missing
parents, layouts and partials, and blocks that replace nothing. Targets are looked up in the theme and its parent
themes; names put together at run time are skipped. The checker does not load plugins: when a theme uses a plugin's
templates, give it the folders they are embedded from, laid out like a theme:

```csharp
Assert.Empty(WebThemeChecker.Check("theme", "assets", ["../MyPlugin/theme"]));
```

Run it before switching a 0.x theme, or keep it in
a test:

```csharp
[Fact] public void Theme_parses() => Assert.Empty(WebThemeChecker.Check("../../src/MySite/theme"));
```

From a clone of this repository: `dotnet run --project tools/CL.WebLogic.ThemeCheck -- path/to/theme` (plugin template folders can follow the
assets folder: `-- path/to/theme assets path/to/plugin/theme`)
(exit code 1 when something needs changing).

## Engines

`theme.templateEngine` is `closure` (compiled delegates, default) or `interpreter` (the reference AST
walker). Both produce identical output; the test suite also checks build-time generated templates
against the same golden files.

### Build-time compiled templates

Applications can optionally compile a theme into C# during their build. Install the matching
`CodeLogic.WebLogic.TemplateCompiler` version as a local .NET tool in the application repository:

```shell
dotnet new tool-manifest
dotnet tool install CodeLogic.WebLogic.TemplateCompiler --version "YOUR_WEBLOGIC_VERSION"
```

In an application using the `CodeLogic.WebLogic` package, set these project properties:

```xml
<PropertyGroup>
  <WebLogicCompileTheme>true</WebLogicCompileTheme>
  <WebLogicThemeDirectory>$(MSBuildProjectDirectory)/theme</WebLogicThemeDirectory>
  <WebLogicCompiledThemeId>my-theme</WebLogicCompiledThemeId>
</PropertyGroup>
```

Register the generated provider in the existing `AddCodeLogicWebLogic` configuration:

```csharp
web.AddCompiledTemplates<CL.WebLogic.Generated.WebCompiledTemplates>();
```

Replace `YOUR_WEBLOGIC_VERSION` with the version of `CodeLogic.WebLogic` used by the app. Set
`theme.compiledTemplateId` in the WebLogic configuration to the same case-sensitive ID:

```json
{ "theme": { "compiledTemplateId": "my-theme" } }
```

Both IDs default to the empty string. Give each independently managed theme a different ID;
changing the configured ID immediately causes the loader to select matching providers or fall back.

The package supplies the build target. The generated C# lives under `obj/`, and the tool runs
on each build so removed and renamed templates are reflected. Restore local tools before building
in CI or Docker. The compiler and runtime must use matching versions; an unsupported generated
format is ignored. Templates still need to be deployed: the theme loader checks the active
source's exact text, including line endings, and uses a generated page only when it matches. Changed templates and plugin
contributions fall back to the closure compiler. An explicit interpreter selection bypasses
generated templates. Layouts, partials, widgets and request data remain dynamic.

The compiler uses the same parser, encoding contexts and rendering operations as the runtime.
It does not make an application Native AOT compatible and is not a guarantee of faster page
loads. When working directly from the repository, the sample's project shows how to point
`WebLogicTemplateCompilerCommand` at a locally built tool and import the build target.
