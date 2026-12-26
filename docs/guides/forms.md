# Forms

A form is a class. Its DataAnnotations are the rules, `[WebField]` and friends are the presentation,
and the same definition drives the markup, the browser validation, the server validation and the
binding back to the model.

## Defining a form

```csharp
[WebForm(Id = "event-signup", Title = "Conference sign-up", SubmitLabel = "Sign me up")]
public sealed class EventSignupForm
{
    [Required, StringLength(80)]
    [WebField(Label = "Full name", Autocomplete = "name")]
    public string? Name { get; set; }

    [Required, WebOptions(Provider = "countries")]
    public string? Country { get; set; }

    [WebShowWhen(nameof(Country), "other"), StringLength(60)]
    [WebField(Label = "Which country?")]
    public string? OtherCountry { get; set; }

    [WebOptions(Provider = "tracks")]
    [WebField(WebFieldType.CheckboxList, Label = "Interesting tracks")]
    public List<string> Tracks { get; set; } = [];

    [WebRepeater(Min = 0, Max = 3)]
    [WebField(Label = "Guests")]
    public List<GuestEntry> Guests { get; set; } = [];

    [WebFile(Extensions = ".png,.jpg,.webp", MaxBytes = 2 * 1024 * 1024, ImagesOnly = true, MaxWidth = 4096, MaxHeight = 4096)]
    public WebUploadedFile? Photo { get; set; }

    [WebField(WebFieldType.Checkbox, Label = "I accept the code of conduct")]
    public bool AcceptConduct { get; set; }
}
```

Register it, plus any options providers and cross-field validators:

```csharp
web.AddForm<EventSignupForm>()
   .AddFormOptions("countries", [new WebFieldOption("dk", "Denmark"), new WebFieldOption("se", "Sweden")])
   .AddFormOptions("tracks", [new WebFieldOption("web", "Web"), new WebFieldOption("security", "Security")])
   .AddFormValidator<EventSignupForm, EventSignupValidator>();
```

Plugins and contributors use `b.MapForm<T>()` / `b.MapFormOptions(provider)`; their forms are removed
with them, and a plugin cannot replace a form the application registered.

**Field types:** Text, TextArea, Email, Password, Number, Range, Date, Time, DateTimeLocal, Color, Tel,
Url, Hidden, Checkbox, CheckboxList, Radio, Select, MultiSelect, Autocomplete, RichText, File, Switch. The type
is inferred from the property type and attributes when not given. `Switch` is a checkbox shown as an on/off switch.
`[WebField(Prefix = "https://", Suffix = ".example")]` (or `.Affix(...)` in code) joins a text to an input or select.

**Rules:** `Required`, `StringLength`, `Range`, `EmailAddress`, `Url`, `Compare`, `RegularExpression`
(with a timeout), plus `IWebFormValidator<T>` for cross-field and async rules (e.g. "name taken").
`[Range(typeof(bool), "true", "true", ErrorMessage = "...")]` is a box that must be ticked. Messages come from the localizer (`IWebTextLocalizer`, keys `forms.required`, `forms.maxLength`, ...; see [Localization](localization.md)).

## Rendering

In a template: `{form:event-signup}` (optional `action="/path"`, `class="..."`, `submit="..."`,
`kit="plain"`). In code: `await request.Forms.RenderAsync<EventSignupForm>(...)`. Without `action` the form
posts to the current path, written URL-encoded (`/%5Chost`, never `/\host`); a path that is not plainly local
(such as `//host`) gets no `action` at all, so the browser posts to the page itself.

The renderer writes labels, help text, ARIA attributes, native validation attributes, the CSRF field,
the anti-bot fields and a JSON schema the client uses for the same rules. Elements, classes and their order come from
the site's [UI kit](ui-kits.md) (`uiKit`, or `kit="..."` for one form). A theme can override one field type with
`forms/fields/{type}.html`; the template gets `name`, `id`, `label`, `help`, `required`, `value`, `errors`, `errorId`,
`control` and `kit`, and wins over the kit.

For a single setting that should save when it changes, without a form, see
[Controls that save at once](client.md#controls-that-save-at-once).

## Handling the post

```csharp
b.MapPage("/signup", async (r, ct) =>
{
    var submission = await r.Forms.BindAsync<EventSignupForm>(ct);
    if (!submission.IsValid)
        return submission.Invalid(fallbackTemplate: "templates/signup");   // 422; JSON for the client
    await signups.SaveAsync(submission.Model, ct);
    return FormResult.Success("Thanks!", "/signup/done");               // JSON for the client, 303 otherwise
}, "POST").AllowAnonymous().WithRateLimit("forms");
```

- Posted by the client (`data-wl-form`): errors appear next to the fields without a reload;
  `FormResult` can carry a message, a redirect, data and client commands.
- Posted without the client (plain `<form method="post">` or no JavaScript): an invalid form re-renders
  `fallbackTemplate` with the values and errors; success redirects with `303` and the message is shown on the next
  page as a toast (a one-shot flash). An invalid form without `fallbackTemplate` goes back to the page it was posted
  from (a Referer on this site) with the errors as a toast, otherwise it gets a plain `422` text answer.
  A success without a redirect goes back to the posted path and query, URL-encoded. Every local redirect is
  written percent-encoded (non-ASCII, spaces, control characters, backslashes) and never as `//host`.
- Flash messages work for any redirect: call `WebFlash.Set(http, "Saved.", "success")` (inject `WebFlash`) and the
  next page that renders `{weblogic_scripts}` shows it once. `WebFlash.Take(http)` reads and clears it if a page
  wants to show it itself (for visitors without JavaScript).
- Repeater items keep the indexes they were posted with: after the client removed an item, `Lines[0]` and
  `Lines[3]` bind as two items, and their errors, show-when conditions and files stay on `Lines[0].…` and
  `Lines[3].…`. An item that posted only a file is an item too.
- `submission.AddError(field, message)` adds server-side errors (empty field = form-level).
- `request.Forms.Prefill(model)` fills an edit form before rendering.
- Posted names match field names case-insensitively (`email`, `Email` and `EMAIL` all bind to `Email`),
  so clients that post lowercase or camelCase names need no mapping; files included. When a name is
  posted twice in different case, a single-value field takes the first value. Only the model's fields
  bind (`[WebIgnore]` properties never do), and a model whose fields differ only in case is refused
  when the form is registered.

## Mapping to entities

`WebFormMapper` (`request.Forms.Mapper`, or inject it) copies values between a form model and an
entity, so a form does not have to be the entity:

```csharp
// Create: a new entity from the form's fields.
var post = r.Forms.Mapper.ToEntity<PostForm, Post>(submission.Model);

// Update: only the form's fields are written; everything else on the entity stays as loaded.
r.Forms.Mapper.ToEntity(submission.Model, existingPost);

// Edit form: fill the form from the entity, then prefill and render it.
r.Forms.Prefill(r.Forms.Mapper.ToForm<Post, PostForm>(existingPost));
```

- Properties pair up by name (case-insensitive). `[WebFormMapFrom("Body")]` on a form property names
  the entity property; on an entity property it names the form property.
- **Form → entity writes only the form's fields** — what binding fills. `[WebIgnore]` properties,
  properties that are not fields, read-only fields (also when an `IWebFormConfigurator` made them read-only),
  uploads (`WebUploadedFile`; store them through `IWebUploadSink`), and read-only and `init`-only entity
  properties are never written.
- Map the submission instead of its model to also leave out the fields that were hidden (show-when) in that
  post, so the entity keeps its values instead of getting the model's defaults:
  `r.Forms.Mapper.ToEntity(submission, existingPost)`.
- Mark sensitive entity properties `[WebFormMapIgnore]` (owner id, roles, password hash, security
  stamp): they are skipped in both directions, even when a form has a field of the same name.
- Conversions are safe or skipped: nullable wrappers, enums by name (and defined numeric values),
  numbers without overflow or a lost fraction, text to and from numbers, enums, `Guid`, `DateOnly`,
  `DateTime` and the other date/time types in invariant culture (ISO 8601), `DateTime` ↔ `DateOnly`, and
  collections of those (copied, never shared). A value that cannot be converted leaves the target
  unchanged. Null or empty text clears a nullable target and leaves a non-nullable one alone.
- Nested objects and repeaters are copied only when the types are assignable; map their entries
  yourself when the shapes differ. Two form properties mapping to the same entity property throw.
- Property maps are cached per type pair (weakly, so plugin types can unload).

## Options and lookups

`IWebFormOptionsProvider` supplies values for selects, radios, checkbox lists and autocomplete
(`GetOptionsAsync`, `SearchAsync`, `IsValidAsync`). Posted values are always checked against the
provider with `IsValidAsync`, autocomplete included (only a field explicitly typed `Text` takes free text):
each distinct value once, and a field posting more than `WebFormService.MaxProviderValuesPerField` (100)
distinct values is refused without any lookup. Fixed options match case-insensitively and the option's own
spelling is stored (`DK` binds as `dk`). Providers are private by default: set `AllowAnonymous` or a `Policy`.
The same rule applies when a form renders: options of a provider the visitor may not read are not written
into the page (the select renders empty). The client calls `/_weblogic/forms/options/{provider}` (rate-limited). `WebFormHttpLookupProvider` proxies an external
HTTPS lookup, only to hosts listed in `forms.allowedLookupHosts`.

Remote validation of a single field (`[WebField(Remote = true)]`) is served at
`/_weblogic/forms/{form}/validate/{field}`; fields without `Remote` are not reachable there. The endpoint
is open to anonymous callers (rate-limited), whatever the form's page requires, so never mark a field
`Remote` when its answer reveals something, such as "this e-mail is already registered" on a sign-in,
reset or magic-link form.

## Uploads

`WebUploadedFile` properties are bound from multipart posts with size, count and extension limits,
magic-byte detection (`DetectedType`) and image dimensions read by WebLogic's own header reader (PNG,
JPEG, GIF, WebP, BMP; a JPEG whose metadata pushes the frame header past the first 64 KB is read by skipping
its segments). The bytes must match the extension; an extension WebLogic has no signature for
(for example `.svg` or `.html`) refuses programs and markup, because storage or a CDN that picks the content
type from the name could serve it as a live page. Markup is text that starts with a tag, or active markup
anywhere in the first 64 KB (`<script`, `<svg`, `<html`, `<!doctype`, `<iframe`, ... tags, an `on…=` handler or a
`javascript:` URL in a tag), in UTF-8, single-byte encodings or UTF-16 with a byte order mark. Text extensions
(`.txt`, `.csv`, `.md`, `.json`) still accept it and store it as `text/plain`. Nothing is stored automatically; call an `IWebUploadSink` (`web.UseUploadSink<T>()`,
default on CL.Storage) or handle the stream yourself. Stored names are random; the original name is
only metadata.

`[WebFile]` limits one field: `MaxBytes` (per file), `MaxFiles`, `MaxTotalBytes` (all files of the field together),
`Extensions`, `ImagesOnly`, `MaxWidth` and `MaxHeight`. Keep `MaxTotalBytes` below the route's `WithBodyLimit`, or
the request is refused with 413 before the form can show a field error.

Limits that differ per tenant, plan or remaining quota are decided per request:

```csharp
public sealed class TenantUploadRules : IWebUploadRules
{
    public ValueTask<WebFileRules> ResolveAsync(WebRequestContext request, string formId, WebFieldDefinition field,
        WebFileRules declared, CancellationToken cancellationToken) =>
        ValueTask.FromResult(request.Security.TenantId == "free" ? declared with { MaxTotalBytes = 5 * 1024 * 1024 } : declared);
}

web.UseUploadRules<TenantUploadRules>();
```

## Wizards

```csharp
public sealed class ProjectWizardForm
{
    [WebStep("basics", Title = "Basics", Order = 1), Required]
    public string? ProjectName { get; set; }

    [WebStep("team", Title = "Team", Order = 2), Range(1, 50)]
    public int TeamSize { get; set; }
}

var submission = await r.Forms.BindAsync<ProjectWizardForm>(ct);
if (!submission.IsComplete || !submission.IsValid)
    return submission.Continue("templates/wizard");    // next step, or the same step with errors
```

Earlier steps travel in a DataProtection-protected token (no server state), each post only accepts
the current step's fields, and the last step validates everything again. Files are not carried between
steps: a file field is checked on its own step only, and the completed submission holds the files of the last
step. Put upload fields on the last step, or store files on their own step through `IWebUploadSink`.

## Anti-bot

On by default per form (`[WebForm(AntiBot = false)]` to turn off, e.g. for sign-in so password
managers can submit at once): a honeypot field and a protected timestamp that rejects posts faster
than `forms.minSubmitSeconds` or older than `forms.maxFormAgeMinutes`. Rejections publish
`FormBotRejectedEvent`.
