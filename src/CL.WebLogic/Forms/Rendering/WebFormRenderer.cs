using System.Text;
using System.Text.Json;
using System.Text.RegularExpressions;
using CL.WebLogic.Forms.AntiBot;
using CL.WebLogic.Forms.Models;
using CL.WebLogic.Forms.Services;
using CL.WebLogic.Forms.Validation;
using CL.WebLogic.Forms.Wizards;
using CL.WebLogic.Runtime.Services;
using CL.WebLogic.UiKits.Models;
using CL.WebLogic.UiKits.Services;

namespace CL.WebLogic.Forms.Rendering;

/// <summary>
/// Renders forms: schema block, CSRF and anti-bot fields, wizard steps, error summary, fields with native validation
/// attributes and ARIA, and the buttons. The UI kit supplies elements, classes and order; a kit's
/// <see cref="IWebUiKitHandler"/> may write a part itself. Every value is HTML-encoded; field ids and error ids match
/// the client's scheme.
/// </summary>
public sealed partial class WebFormRenderer
{
    private readonly WebFormRendererServices _services;

    /// <summary>Creates the renderer.</summary>
    public WebFormRenderer(WebFormRendererServices services) =>
        _services = services ?? throw new ArgumentNullException(nameof(services));

    /// <summary>Renders the form.</summary>
    public async ValueTask<string> RenderAsync(WebFormRenderRequest request, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(request);
        var definition = request.Definition;
        var kit = request.Kit ?? _services.Kits.Current;
        var pass = new Pass
        {
            Html = _services.Builders.Get(),
            Request = request,
            Kit = kit,
            Messages = _services.Messages,
            Handlers = _services.Kits.HandlersOf(kit),
            FormId = FormElementId(definition),
            Errors = request.Errors ?? new WebFormErrors(),
            Visible = WebFormVisibility.For(definition, request.Values),
            CancellationToken = cancellationToken
        };
        var html = pass.Html;
        try
        {
            await RenderFormAsync(pass).ConfigureAwait(false);
            await OverrideAsync(pass, WebFormPart.Form, 0).ConfigureAwait(false);
            return html.ToString();
        }
        finally
        {
            _services.Builders.Return(html);
        }
    }

    private async ValueTask RenderFormAsync(Pass pass)
    {
        var (html, request, kit) = (pass.Html, pass.Request, pass.Kit);
        var definition = request.Definition;
        var steps = definition.Steps;
        var stepIndex = steps.Count == 0 ? 0 : Math.Clamp(request.StepIndex, 0, steps.Count - 1);
        var fields = definition.FieldsOf(steps.Count == 0 ? null : steps[stepIndex].Name).ToList();
        var action = request.Action ?? DefaultAction(request);

        var form = kit.Part(WebUiKitPart.Form)!;
        html.Append("<form id=\"").Append(A(pass.FormId)).Append('"');
        WebUiKitMarkup.Class(html, form.Class, request.CssClass);
        WebUiKitMarkup.Attributes(html, form);
        html.Append(" method=\"post\"");
        if (action is not null)
            html.Append(" action=\"").Append(A(action)).Append('"');
        html.Append(" data-wl-form=\"").Append(A(definition.Id)).Append('"');
        if (fields.Any(f => f.Type == WebFieldType.File || (f.Repeater?.Fields.Any(c => c.Type == WebFieldType.File) ?? false)))
            html.Append(" enctype=\"multipart/form-data\"");
        html.Append(">\n");

        // The default encoder escapes <, > and &, so the JSON cannot close the script element. A form with another kit
        // than the site carries what the client needs of it.
        var clientKit = kit == _services.Kits.Current ? null : kit.ClientForm;
        html.Append("<script type=\"application/json\" data-wl-form-schema>")
            .Append(JsonSerializer.Serialize(WebFormSchema.Build(definition, fields, _services.Messages, clientKit), WebJson.Default))
            .Append("</script>\n");
        AppendHiddenFields(html, request, definition, steps.Count > 0);
        if (steps.Count > 0)
        {
            var start = html.Length;
            AppendSteps(html, kit, steps, stepIndex);
            await OverrideAsync(pass, WebFormPart.Steps, start).ConfigureAwait(false);
        }

        html.Append("<div data-wl-form-summary>");
        if (pass.Errors.Any)
        {
            var start = html.Length;
            var tag = WebUiKitMarkup.Open(html, WebUiKitPart.Summary, kit.Part(WebUiKitPart.Summary)!, ownRole: true);
            html.Append(" role=\"alert\" data-wl-error=\"\">")
                .Append(A(pass.Errors.Form.Count > 0 ? string.Join(' ', pass.Errors.Form) : _services.Messages.Template("summary"))).Append("</").Append(tag).Append('>');
            await OverrideAsync(pass, WebFormPart.Summary, start).ConfigureAwait(false);
        }
        html.Append("</div>\n");

        foreach (var field in fields)
            await AppendFieldAsync(pass, field, "").ConfigureAwait(false);

        var actionsStart = html.Length;
        AppendActions(html, kit, pass.Messages, request, stepIndex, last: steps.Count == 0 || stepIndex == steps.Count - 1);
        await OverrideAsync(pass, WebFormPart.Actions, actionsStart).ConfigureAwait(false);
        html.Append("</form>");
    }

    /// <summary>Lets the kit's handlers replace what was written since <paramref name="start"/>.</summary>
    private static async ValueTask OverrideAsync(Pass pass, WebFormPart part, int start, FieldState? field = null)
    {
        if (pass.Handlers.Count == 0)
            return;
        var html = pass.Html;
        var context = Context(pass, html.ToString(start, html.Length - start), field);
        foreach (var handler in pass.Handlers)
        {
            if (await handler.RenderAsync(part, context, pass.CancellationToken).ConfigureAwait(false) is not { } replacement)
                continue;
            html.Length = start;
            html.Append(replacement);
            return;
        }
    }

    private static WebFormPartContext Context(Pass pass, string standard, FieldState? field) => new()
    {
        Kit = pass.Kit,
        Request = pass.Request,
        Standard = standard,
        Field = field?.Field,
        Key = field?.Key ?? "",
        Id = field?.Id ?? "",
        ErrorId = field?.ErrorId ?? "",
        Values = field?.Values ?? default,
        Errors = field?.Errors ?? []
    };

    /// <summary>
    /// The current path, escaped (a decoded <c>/%5Chost</c> would read as <c>/\host</c>, which browsers
    /// treat as <c>//host</c>). Null (no <c>action</c>: the browser posts to the page itself) when there is
    /// no request or the path is not a plain local one, such as <c>//host</c>.
    /// </summary>
    private static string? DefaultAction(WebFormRenderRequest request)
    {
        if (request.HttpContext?.Request is not { } http)
            return null;
        var action = http.PathBase.ToUriComponent() + http.Path.ToUriComponent();
        return action.Length > 0 && WebUrl.IsLocal(action) ? action : null;
    }

    /// <summary>The id of the form element.</summary>
    public static string FormElementId(WebFormDefinition definition) => "wl-form-" + (definition ?? throw new ArgumentNullException(nameof(definition))).Id;

    /// <summary>The HTML input type of a field type.</summary>
    public static string InputType(WebFieldType type) => type switch
    {
        WebFieldType.Email => "email",
        WebFieldType.Password => "password",
        WebFieldType.Number => "number",
        WebFieldType.Range => "range",
        WebFieldType.Date => "date",
        WebFieldType.Time => "time",
        WebFieldType.DateTimeLocal => "datetime-local",
        WebFieldType.Color => "color",
        WebFieldType.Tel => "tel",
        WebFieldType.Url => "url",
        WebFieldType.Hidden => "hidden",
        WebFieldType.Checkbox or WebFieldType.CheckboxList or WebFieldType.Switch => "checkbox",
        WebFieldType.Radio => "radio",
        WebFieldType.File => "file",
        WebFieldType.Select or WebFieldType.MultiSelect => "select",
        WebFieldType.TextArea or WebFieldType.RichText => "textarea",
        _ => "text"
    };

    private void AppendHiddenFields(StringBuilder html, WebFormRenderRequest request, WebFormDefinition definition, bool wizard)
    {
        var config = _services.Config.Current;
        if (request.HttpContext is { } http)
            Hidden(html, config.Security.Csrf.FieldName, _services.Csrf.GetToken(http));
        if (definition.AntiBot)
        {
            if (config.Forms.Honeypot)
            {
                html.Append("<div hidden aria-hidden=\"true\"><label>Leave this field empty <input type=\"text\" name=\"")
                    .Append(WebFormAntiBot.HoneypotField).Append("\" value=\"\" tabindex=\"-1\" autocomplete=\"off\"></label></div>\n");
            }
            Hidden(html, WebFormAntiBot.TimestampField, _services.AntiBot.IssueTimestamp(definition.Id));
        }
        if (wizard && request.WizardToken is not null)
            Hidden(html, WebWizardState.TokenField, request.WizardToken);
        if (wizard && request.OptionsToken is not null)
            Hidden(html, WebWizardState.OptionsField, request.OptionsToken);
    }

    private static void AppendSteps(StringBuilder html, WebUiKit kit, IReadOnlyList<WebFormStep> steps, int current)
    {
        var list = WebUiKitMarkup.Open(html, WebUiKitPart.Steps, kit.Part(WebUiKitPart.Steps)!);
        html.Append(" data-wl-form-steps>");
        for (var i = 0; i < steps.Count; i++)
        {
            var (part, textPart) = i == current ? (WebUiKitPart.StepCurrent, WebUiKitPart.StepTextCurrent)
                : i < current ? (WebUiKitPart.StepDone, WebUiKitPart.StepTextDone)
                : (WebUiKitPart.Step, WebUiKitPart.StepText);
            var step = WebUiKitMarkup.Open(html, part, kit.Part(part)!);
            if (i == current)
                html.Append(" aria-current=\"step\"");
            html.Append('>');
            var text = kit.Part(textPart) is { } inner ? WebUiKitMarkup.Open(html, textPart, inner) : null;
            if (text is not null)
                html.Append('>');
            html.Append(A(steps[i].Title));
            if (text is not null)
                html.Append("</").Append(text).Append('>');
            html.Append("</").Append(step).Append('>');
        }
        html.Append("</").Append(list).Append(">\n");
    }

    private static void AppendActions(StringBuilder html, WebUiKit kit, WebFormMessages messages, WebFormRenderRequest request, int stepIndex, bool last)
    {
        var row = WebUiKitMarkup.Open(html, WebUiKitPart.Actions, kit.Part(WebUiKitPart.Actions)!);
        html.Append('>');
        if (!kit.SubmitFirst)
            Back();
        html.Append("<button type=\"submit\"");
        Styled(html, kit.Part(WebUiKitPart.Submit)!);
        html.Append('>').Append(A(request.SubmitLabel ?? (last ? request.Definition.OwnSubmitLabel ?? messages.Template("submit") : messages.Template("next")))).Append("</button>");
        if (kit.SubmitFirst)
            Back();
        html.Append("</").Append(row).Append(">\n");

        void Back()
        {
            if (stepIndex == 0)
                return;
            html.Append("<button type=\"submit\"");
            Styled(html, kit.Part(WebUiKitPart.Back)!);
            html.Append(" name=\"").Append(WebWizardState.BackField).Append("\" value=\"1\" formnovalidate>").Append(A(messages.Template("back"))).Append("</button>");
        }
    }

    /// <summary>Class and attributes of a kit element whose tag and type are already written.</summary>
    private static void Styled(StringBuilder html, WebUiKitElement element, string? extraClass = null, bool ownRole = false)
    {
        WebUiKitMarkup.Class(html, element.Class, extraClass);
        WebUiKitMarkup.Attributes(html, element, ownRole);
    }

    private static void Hidden(StringBuilder html, string name, string value) =>
        html.Append("<input type=\"hidden\" name=\"").Append(A(name)).Append("\" value=\"").Append(A(value)).Append("\">\n");

    private static string A(string? value) => WebUiKitMarkup.Encode(value);

    /// <summary>A field key as an id fragment (same rule as the client).</summary>
    private static string IdPart(string key) => NonIdChars().Replace(key, "_");

    [GeneratedRegex(@"[^\w-]", RegexOptions.CultureInvariant, 1000)]
    private static partial Regex NonIdChars();

    /// <summary>One render.</summary>
    private sealed record Pass
    {
        public required StringBuilder Html { get; init; }
        public required WebFormRenderRequest Request { get; init; }
        public required WebUiKit Kit { get; init; }
        public required WebFormMessages Messages { get; init; }
        public required IReadOnlyList<IWebUiKitHandler> Handlers { get; init; }
        public required string FormId { get; init; }
        public required WebFormErrors Errors { get; init; }
        public required Func<string, bool> Visible { get; init; }
        public required CancellationToken CancellationToken { get; init; }
    }
}
