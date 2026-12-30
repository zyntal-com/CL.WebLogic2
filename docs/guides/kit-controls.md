# Server side of the kit's controls

Some controls of [WebLogic.UIKit](web-ui-kit.md) send things on their own, outside an ordinary form. These helpers check
what arrives. They keep nothing: saving, and deciding who may do what, is your application's part.

| Control | What arrives | Helper |
|---|---|---|
| Drop zone, image editor with `data-save` | Files | `request.CheckUploadsAsync` |
| Signature field | Three form fields | `WebSignatureReader` |
| Drag lists with `data-save` | A JSON drop | `WebDrop`, `WebDragOrder` |
| Message and reply forms | A form | `request.ReadMessageAsync`, `request.PushMessageAsync` |

The routes are ordinary routes: they require sign-in unless you say otherwise, and the antiforgery check applies (the
kit sends the token through the WebLogic client, so keep `{weblogic_scripts}` in the layout). Give each one a rate limit
and a body limit. `samples/Showcase/Pages/DeskPages.cs` has all four.

## Loose uploads

```html
<input type="file" name="pictures" accept="image/*" multiple data-max-files="4" data-wui="dropzone" data-save="/pictures">
```

```csharp
var rules = new WebFileRules { ImagesOnly = true, Extensions = [".jpg", ".png"], MaxFiles = 4, MaxBytes = 3_000_000 };

b.MapApi("/pictures", async (r, ct) =>
{
    var files = await r.CheckUploadsAsync("pictures", rules, ct);
    if (!files.IsSuccess)
        return WebResult.Problem(files.Error); // the kit shows the message and keeps the pictures
    var sink = r.GetRequiredService<IWebUploadSink>();
    foreach (var file in files.Value!)
    {
        var saved = await sink.SaveAsync(file, "pictures", ct);
        if (!saved.IsSuccess)
            return WebResult.Problem(saved.Error);
    }
    return WebResult.NoContent();
}, "POST").WithRateLimit("forms").WithBodyLimit(13_000_000);
```

The checks are those of a [form's file field](forms.md): count, size, extension, the bytes against the extension, and
image dimensions. One refused file refuses all. The name is the one the kit posts under: the field's `name` for a drop
zone, and `data-name`, else the field's `name`, else `picture`, for the editor. Without `WebFileRules` values the default
is one file of the types in `forms.allowedExtensions`.

Limits of the check: an image is not decoded or re-encoded, so camera notes such as the place a photo was taken stay in
the file when somebody posts it without the kit. A quota over many requests is yours to count.

## Signatures

```html
<input class="wui-input" data-wui="signature" name="signature" required maxlength="20000">
```

```csharp
var form = await r.ReadFormAsync(ct);
var signature = WebSignatureReader.Read(form, "signature");
if (!signature.IsSuccess)
    return WebResult.Problem(signature.Error);
string store = signature.Value!.Value;   // SVG path data, or the typed name
string picture = signature.Value.ToSvg(); // made on the server
```

The kit posts `signature`, `signature__kind` (`drawn` or `typed`) and `signature__picture` (a PNG). A drawing must be
path data as the pad writes it, inside its 600 × 240 box, with lines of at least `MinStrokeLength` in all. A typed name
is trimmed, without control characters, at most 200 characters. Without the script the field holds a name and counts as
typed. `WebSignatureRules` changes the limits, turns typing off or requires the picture.

Nothing can show who signed, or that the PNG shows the path: the browser can send any 600 × 240 picture. Store `Value`,
make pictures from it with `ToSvg()`, and keep who was signed in and when beside it.

## Drag order

```html
<ul data-wui="drag" data-list="jobs" data-save="/jobs/order">
  <li data-id="12">Order more oak</li>
</ul>
```

```csharp
b.MapApi("/jobs/order", async (r, ct) =>
{
    var body = await r.BindJsonAsync<WebDrop>(ct);
    if (!body.IsValid)
        return body.ToProblem();
    var drop = body.Model!;
    if (drop.From != "jobs" || drop.To != "jobs")
        return WebResult.Problem(400, "That cannot be moved there.");
    var ids = await jobs.IdsOfAsync(r.Identity.UserId!, ct); // your store: what this user may arrange, in order
    var order = WebDragOrder.Place(drop, ids, ids);
    if (!order.IsSuccess)
        return WebResult.Problem(order.Error);             // 409: the kit puts the item back
    await jobs.SaveOrderAsync(r.Identity.UserId!, order.Value!, ct);
    return WebResult.NoContent();
}, "POST").WithRateLimit("forms").WithBodyLimit(64 * 1024);
```

`Place(drop, list, movable)` takes the ids stored in the target list and the ids the user may move. It moves the one item
and leaves the rest where they are, so items that the page did not show (filtered, paged, added by somebody else) are not
lost. A foreign id, an item the user may not move and a list that has changed all get the same conflict. Between two
lists, pass the target list's ids and the ids of the source list the user may take from, and save both in one
transaction. A drop on a zone (`drop.IsZone`, such as a bin) has no order: handle it first.

Ids are text. Two people arranging at once can still overwrite each other between reading and saving; use a transaction
or a version number where that matters.

## Messages

```html
<form class="wui-answer" method="post" action="/messages/reply" data-wl-form data-wl-validate="native" data-wl-reset>
  {csrf}<input type="hidden" name="thread" value="{model:Id}">
  <textarea class="wui-input" name="text" rows="2" required maxlength="2000" aria-label="Reply"></textarea>
  <button class="wui-button wui-icon-send" type="submit">Send</button>
</form>
```

```csharp
b.MapApi("/messages/reply", async (r, ct) =>
{
    var message = await r.ReadMessageAsync(null, ct); // form fields, or JSON with the same names
    if (!message.IsSuccess)
        return WebResult.Problem(message.Error);
    var people = await threads.PeopleInAsync(message.Value!.Thread, ct); // your store; empty when there is none
    if (!people.Contains(r.Identity.UserId!))
        return WebResult.Problem(404, "That conversation does not exist.");
    await threads.AddAsync(message.Value.Thread!, r.Identity.UserId!, message.Value.Text, ct);
    await r.PushMessageAsync(people, "app.message",
        new { thread = message.Value.Thread, from = r.Identity.UserId, text = message.Value.Text }, ct);
    return FormResult.Success(redirect: r.IsWebLogicClient ? null : "/messages");
}, "POST").WithRateLimit("forms").WithBodyLimit(16 * 1024);
```

`PushMessageAsync` sends to each participant's connections, in the request's tenant, and sends nothing unless the sender
is one of them. It takes at most 100 people; publish to a [group or permission](realtime.md) for more. Check membership
before you save, as above. `Thread` and `To` come from the browser, so never build the list of people from them alone.

The kit has no script that adds a message to a list, so write a few lines in your site's own script and only set text,
never HTML:

```js
wl.realtime.subscribe('app.message', ({ data }) => {
  const bubble = document.createElement('p');
  bubble.className = 'wui-bubble';
  bubble.textContent = data.text;
  const item = document.createElement('li');
  item.className = 'wui-message';
  item.append(bubble);
  document.getElementById('messages-' + data.thread)?.append(item);
});
```

The browser has to be connected: set `realtime.clientAutoConnect`. Realtime reaches only who is connected, so the saved
conversation is what a page shows when it is opened.
