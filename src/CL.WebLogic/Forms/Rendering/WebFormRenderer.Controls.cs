using System.Globalization;
using System.Text;
using CL.WebLogic.Forms.Models;
using CL.WebLogic.Forms.Uploads.Parts;
using CL.WebLogic.UiKits.Models;
using CL.WebLogic.UiKits.Services;
using Microsoft.AspNetCore.Http;
using Microsoft.Extensions.DependencyInjection;

namespace CL.WebLogic.Forms.Rendering;

public sealed partial class WebFormRenderer
{
    /// <summary>The control of a field, written to its own buffer: theme templates and handlers get it as a value.</summary>
    private async ValueTask<string> ControlAsync(Pass pass, FieldState state)
    {
        var html = _services.Builders.Get();
        try
        {
            var inner = pass with { Html = html };
            if (state.Field.IsCheck)
                await AppendCheckAsync(inner, state).ConfigureAwait(false);
            else if (state.Field.Type is WebFieldType.Radio or WebFieldType.CheckboxList)
                await AppendChoicesAsync(inner, state).ConfigureAwait(false);
            else
                AppendInput(inner, state);
            await OverrideAsync(inner, WebFormPart.Control, 0, state).ConfigureAwait(false);
            return html.ToString();
        }
        finally
        {
            _services.Builders.Return(html);
        }
    }

    // ── Inputs ──────────────────────────────────────────────────────────────

    /// <summary>[input group: prefix] [wrap: input] [suffix].</summary>
    private static void AppendInput(Pass pass, FieldState state)
    {
        var (html, kit, field) = (pass.Html, pass.Kit, state.Field);
        var grouped = field.Prefix is not null || field.Suffix is not null;
        var wrap = kit.Part(WebUiKitPart.Wrap, field.Type);
        string? groupTag = null, wrapTag = null;
        if (grouped)
        {
            groupTag = WebUiKitMarkup.Open(html, WebUiKitPart.InputGroup, kit.Part(WebUiKitPart.InputGroup, field.Type)!);
            html.Append(" data-wl-input-group"); // suggestions open below the whole group
            Marker(html, state, outermost: true);
            html.Append('>');
            Affix(field.Prefix, WebUiKitPart.Prefix);
        }
        if (wrap is not null)
        {
            wrapTag = WebUiKitMarkup.Open(html, WebUiKitPart.Wrap, wrap);
            Marker(html, state, outermost: !grouped);
            html.Append('>');
        }

        var element = kit.Part(WebUiKitPart.Input, field.Type)!;
        var outer = !grouped && wrap is null;
        if (field.Type is WebFieldType.TextArea or WebFieldType.RichText)
            AppendTextArea(pass, state, element, outer);
        else if (field.Type is WebFieldType.Select or WebFieldType.MultiSelect)
            AppendSelect(pass, state, element, outer);
        else
            AppendTextInput(pass, state, element, outer);

        if (wrapTag is not null)
            html.Append("</").Append(wrapTag).Append('>');
        if (groupTag is not null)
        {
            Affix(field.Suffix, WebUiKitPart.Suffix);
            html.Append("</").Append(groupTag).Append('>');
        }

        void Affix(string? text, WebUiKitPart part)
        {
            if (text is null)
                return;
            var tag = WebUiKitMarkup.Open(html, part, kit.Part(part, field.Type)!);
            html.Append('>').Append(A(text)).Append("</").Append(tag).Append('>');
        }
    }

    private static void AppendTextInput(Pass pass, FieldState state, WebUiKitElement element, bool outermost)
    {
        var (html, field) = (pass.Html, state.Field);
        html.Append("<input type=\"").Append(InputType(field.Type)).Append('"');
        var suggests = field.Type == WebFieldType.Autocomplete && field.OptionsProvider is not null;
        Styled(html, element, InputClass(pass, state), ownRole: suggests);
        Common(html, state);
        if (field.Type == WebFieldType.File)
        {
            if ((field.File?.MaxFiles ?? 1) > 1) html.Append(" multiple");
            var accept = field.File?.Extensions.Count > 0 ? field.File.Extensions : (field.File?.ImagesOnly == true ? ["image/*"] : []);
            if (accept.Count > 0) html.Append(" accept=\"").Append(A(string.Join(',', accept))).Append('"');
            // Without a request there is nobody to give an upload grant to: the files then go with the form.
            if (field.File is { InParts: true } rules && pass.Request.HttpContext is not null) InParts(html, pass.Request.HttpContext, pass.Request.Definition.Id, state.Key, rules);
        }
        else
        {
            if (field.Type != WebFieldType.Password && state.Value.Length > 0) html.Append(" value=\"").Append(A(state.Value)).Append('"');
            Length(html, field);
            if (field.Min is not null) html.Append(" min=\"").Append(A(field.Min)).Append('"');
            if (field.Max is not null) html.Append(" max=\"").Append(A(field.Max)).Append('"');
            if (field.StepValue is not null) html.Append(" step=\"").Append(A(field.StepValue)).Append('"');
            if (field.Pattern is not null && WebHtmlPattern.Convert(field.Pattern) is { } pattern) html.Append(" pattern=\"").Append(A(pattern)).Append('"');
            if (suggests)
                html.Append(" data-wl-autocomplete=\"").Append(A(field.OptionsProvider!)).Append("\" role=\"combobox\" aria-autocomplete=\"list\" aria-expanded=\"false\"");
        }
        Marker(html, state, outermost);
        html.Append('>');
    }

    /// <summary>Where the client sends the parts, and the limits it can check before it starts.</summary>
    private static void InParts(StringBuilder html, HttpContext http, string formId, string key, WebFileRules rules)
    {
        var address = http.RequestServices.GetRequiredService<WebPartUploads>().Address(http, formId, key);
        html.Append(" data-wl-upload=\"").Append(A(address)).Append('"');
        foreach (var (name, limit) in new (string, long?)[] { ("max-files", rules.MaxFiles), ("max-bytes", rules.MaxBytes), ("max-total", rules.MaxTotalBytes), ("max-width", rules.MaxWidth), ("max-height", rules.MaxHeight) })
        {
            if (limit is { } value)
                html.Append(" data-wl-").Append(name).Append("=\"").Append(value.ToString(CultureInfo.InvariantCulture)).Append('"');
        }
    }

    private static void AppendTextArea(Pass pass, FieldState state, WebUiKitElement element, bool outermost)
    {
        var html = pass.Html;
        WebUiKitMarkup.Open(html, WebUiKitPart.Input, element, InputClass(pass, state), "textarea");
        Common(html, state);
        Length(html, state.Field);
        if (state.Field.Type == WebFieldType.RichText) html.Append(" data-wl-richtext");
        html.Append(" rows=\"4\"");
        Marker(html, state, outermost);
        html.Append('>').Append(A(state.Value)).Append("</textarea>");
    }

    private static void AppendSelect(Pass pass, FieldState state, WebUiKitElement element, bool outermost)
    {
        var (html, field) = (pass.Html, state.Field);
        WebUiKitMarkup.Open(html, WebUiKitPart.Input, element, InputClass(pass, state), "select");
        Common(html, state);
        if (field.Type == WebFieldType.MultiSelect) html.Append(" multiple");
        Marker(html, state, outermost);
        html.Append('>');
        if (field.Type == WebFieldType.Select)
            html.Append("<option value=\"\">").Append(A(field.Placeholder ?? pass.Messages.Template("choose"))).Append("</option>");
        foreach (var group in Options(pass, state).GroupBy(o => o.Group))
        {
            if (group.Key is not null) html.Append("<optgroup label=\"").Append(A(group.Key)).Append("\">");
            foreach (var option in group)
            {
                html.Append("<option value=\"").Append(A(option.Value)).Append('"');
                if (state.Values.Contains(option.Value, StringComparer.OrdinalIgnoreCase)) html.Append(" selected");
                if (option.Disabled) html.Append(" disabled");
                html.Append('>').Append(A(option.Label)).Append("</option>");
            }
            if (group.Key is not null) html.Append("</optgroup>");
        }
        html.Append("</select>");
    }

    // ── Checkboxes, switches and radio buttons ──────────────────────────────

    /// <summary>One checkbox or switch with its label (and, when the kit has a content element, its help and error).</summary>
    private static async ValueTask AppendCheckAsync(Pass pass, FieldState state)
    {
        var (html, kit, field) = (pass.Html, pass.Kit, state.Field);
        var check = kit.Part(WebUiKitPart.Check, field.Type);
        var content = kit.Part(WebUiKitPart.Content, field.Type);
        state.HasContent = content is not null;
        string? checkTag = null;
        if (check is not null)
        {
            checkTag = WebUiKitMarkup.Open(html, WebUiKitPart.Check, check);
            Marker(html, state, outermost: true);
            html.Append('>');
        }

        void Input()
        {
            html.Append("<input type=\"checkbox\"");
            Styled(html, kit.Part(WebUiKitPart.CheckInput, field.Type)!, InputClass(pass, state), ownRole: field.Type == WebFieldType.Switch);
            html.Append(" value=\"true\"");
            Common(html, state);
            if (state.Value is "true" or "on" or "1") html.Append(" checked");
            if (field.Type == WebFieldType.Switch) html.Append(" role=\"switch\"");
            html.Append('>');
        }

        if (content is null)
        {
            AppendCheckLabel(pass, state.Layout, field.Type, state.Id, Input, () => AppendLabelText(html, kit, state), alone: check is null);
        }
        else
        {
            Wrapped(pass, field.Type, Input);
            var contentTag = WebUiKitMarkup.Open(html, WebUiKitPart.Content, content);
            html.Append(" data-wl-error-slot>");
            WebUiKitMarkup.Open(html, WebUiKitPart.CheckLabel, kit.Part(WebUiKitPart.CheckLabel, field.Type)!);
            html.Append(" for=\"").Append(A(state.Id)).Append("\">");
            CheckText(pass, field.Type, () => AppendLabelText(html, kit, state));
            html.Append("</label>");
            // A theme template writes them itself, wherever it wants.
            if (!state.Themed)
            {
                await AppendHelpAsync(pass, state).ConfigureAwait(false);
                await AppendErrorAsync(pass, state).ConfigureAwait(false);
            }
            html.Append("</").Append(contentTag).Append('>');
        }
        if (checkTag is not null)
            html.Append("</").Append(checkTag).Append('>');
    }

    /// <summary>A list of radio buttons or checkboxes in a fieldset.</summary>
    private static async ValueTask AppendChoicesAsync(Pass pass, FieldState state)
    {
        var (html, kit, field) = (pass.Html, pass.Kit, state.Field);
        WebUiKitMarkup.Open(html, WebUiKitPart.Group, kit.Part(WebUiKitPart.Group, field.Type)!);
        if (state.DescribedBy.Length > 0) html.Append(" aria-describedby=\"").Append(A(state.DescribedBy)).Append('"');
        Marker(html, state, outermost: !state.Layout.ErrorBeforeControl);
        html.Append('>');
        WebUiKitMarkup.Open(html, WebUiKitPart.Legend, kit.Part(WebUiKitPart.Legend, field.Type)!);
        html.Append('>');
        AppendLabelText(html, kit, state);
        html.Append("</legend>");

        // "Before the control" is before the choices: the legend has to stay the first thing in its fieldset.
        if (!state.Themed && state.Layout.HelpBefore)
            await AppendHelpAsync(pass, state).ConfigureAwait(false);
        if (!state.Themed && state.Layout.ErrorBeforeControl)
            await AppendErrorAsync(pass, state).ConfigureAwait(false);

        string? listTag = null;
        if (kit.Part(WebUiKitPart.Options, field.Type) is var list && (list is not null || state.Layout.ErrorBeforeControl))
        {
            listTag = WebUiKitMarkup.Open(html, WebUiKitPart.Options, list ?? WebUiKitElement.Empty);
            Marker(html, state, outermost: state.Layout.ErrorBeforeControl);
            html.Append('>');
        }
        var index = 0;
        foreach (var option in Options(pass, state))
        {
            var id = state.Id + "-" + index++;
            var check = kit.Part(WebUiKitPart.Check, field.Type);
            string? checkTag = null;
            if (check is not null)
            {
                checkTag = WebUiKitMarkup.Open(html, WebUiKitPart.Check, check);
                html.Append('>');
            }
            AppendCheckLabel(pass, state.Layout, field.Type, id, () =>
            {
                html.Append("<input type=\"").Append(InputType(field.Type)).Append('"');
                Styled(html, kit.Part(WebUiKitPart.CheckInput, field.Type)!, InputClass(pass, state));
                html.Append(" id=\"").Append(A(id)).Append("\" name=\"").Append(A(state.Key)).Append("\" value=\"").Append(A(option.Value)).Append('"');
                if (state.Values.Contains(option.Value, StringComparer.OrdinalIgnoreCase)) html.Append(" checked");
                if (option.Disabled || field.ReadOnly) html.Append(" disabled");
                if (state.Invalid) html.Append(" aria-invalid=\"true\"");
                if (field.Required && field.Type == WebFieldType.Radio) html.Append(" required");
                html.Append('>');
            }, () => html.Append(A(option.Label)), alone: false);
            if (checkTag is not null)
                html.Append("</").Append(checkTag).Append('>');
        }
        if (listTag is not null)
            html.Append("</").Append(listTag).Append('>');
        html.Append("</fieldset>");
    }

    // An input and its label, in the kit's order. `alone`: nothing is around both, so an error right before or after the
    // control goes next to whichever of them comes first or last.
    private static void AppendCheckLabel(Pass pass, WebUiKitFieldLayout layout, WebFieldType type, string id, Action input, Action text, bool alone)
    {
        var html = pass.Html;
        var (around, labelFirst) = (layout.CheckLabel == "around", layout.CheckLabel == "before");
        var marker = !alone ? null : layout.ErrorAfterControl ? " data-wl-control" : layout.ErrorBeforeControl ? " data-wl-control=\"before\"" : null;
        var onLabel = around || labelFirst == layout.ErrorBeforeControl;
        if (!around && !labelFirst)
            Wrapped(pass, type, input, onLabel ? null : marker);
        WebUiKitMarkup.Open(html, WebUiKitPart.CheckLabel, pass.Kit.Part(WebUiKitPart.CheckLabel, type)!);
        html.Append(" for=\"").Append(A(id)).Append('"').Append(onLabel ? marker : null).Append('>');
        if (around)
        {
            Wrapped(pass, type, input);
            html.Append(' ');
        }
        CheckText(pass, type, text);
        html.Append("</label>");
        if (labelFirst)
            Wrapped(pass, type, input, onLabel ? null : marker);
    }

    private static void CheckText(Pass pass, WebFieldType type, Action text)
    {
        var tag = pass.Kit.Part(WebUiKitPart.CheckText, type) is { } part ? WebUiKitMarkup.Open(pass.Html, WebUiKitPart.CheckText, part) : null;
        if (tag is not null)
            pass.Html.Append('>');
        text();
        if (tag is not null)
            pass.Html.Append("</").Append(tag).Append('>');
    }

    // The input (with the empty element the kit draws it with) in the kit's wrapper.
    private static void Wrapped(Pass pass, WebFieldType type, Action input, string? marker = null)
    {
        var html = pass.Html;
        var wrapTag = pass.Kit.Part(WebUiKitPart.Wrap, type) is { } wrap ? WebUiKitMarkup.Open(html, WebUiKitPart.Wrap, wrap) : null;
        if (wrapTag is not null)
            html.Append(marker).Append('>');
        input();
        if (wrapTag is null)
            html.Insert(html.Length - 1, marker); // inside the tag it just closed
        if (pass.Kit.Part(WebUiKitPart.CheckMark, type) is { } mark)
        {
            var tag = WebUiKitMarkup.Open(html, WebUiKitPart.CheckMark, mark);
            html.Append(" aria-hidden=\"true\"></").Append(tag).Append('>');
        }
        if (wrapTag is not null)
            html.Append("</").Append(wrapTag).Append('>');
    }

    // ── Attributes ──────────────────────────────────────────────────────────

    /// <summary>
    /// What the client needs to know about the control's outermost element: where an error goes (when that is right after
    /// the control) and which CSS property follows a slider. Written only when the kit asks for it.
    /// </summary>
    private static void Marker(StringBuilder html, FieldState state, bool outermost)
    {
        if (!outermost)
            return;
        if (state.Layout.ErrorAfterControl)
            html.Append(" data-wl-control");
        else if (state.Layout.ErrorBeforeControl)
            html.Append(" data-wl-control=\"before\"");
        if (state.Field.Type == WebFieldType.Range && state.Layout.ValueVariable is { } variable)
            html.Append(" data-wl-value-variable=\"").Append(variable).Append('"');
    }

    private static IReadOnlyList<WebFieldOption> Options(Pass pass, FieldState state) =>
        pass.Request.ProviderOptions.TryGetValue(WebFormRenderRequest.OptionsKey(state.Key), out var loaded) ? loaded : state.Field.Options;

    /// <summary>The invalid class, and a class the field itself asks for.</summary>
    private static string? InputClass(Pass pass, FieldState state)
    {
        var own = state.Field.InputAttributes.GetValueOrDefault("class");
        return !state.Invalid ? own : own is null ? pass.Kit.InvalidClass : pass.Kit.InvalidClass + " " + own;
    }

    private static void Common(StringBuilder html, FieldState state)
    {
        var field = state.Field;
        html.Append(" id=\"").Append(A(state.Id)).Append("\" name=\"").Append(A(state.Key)).Append('"');
        if (field.Required) html.Append(" required");
        if (state.Invalid) html.Append(" aria-invalid=\"true\"");
        if (state.DescribedBy.Length > 0) html.Append(" aria-describedby=\"").Append(A(state.DescribedBy)).Append('"');
        if (field.ReadOnly) html.Append(field.IsCheck || field.Type is WebFieldType.Select or WebFieldType.MultiSelect or WebFieldType.File ? " disabled" : " readonly");
        if (field.Placeholder is not null && !field.IsCheck && field.Type != WebFieldType.Select) html.Append(" placeholder=\"").Append(A(field.Placeholder)).Append('"');
        var autocomplete = field.Autocomplete ?? (field.Type == WebFieldType.Autocomplete ? "off" : null);
        if (autocomplete is not null) html.Append(" autocomplete=\"").Append(A(autocomplete)).Append('"');
        foreach (var (name, value) in field.InputAttributes)
        {
            if (!string.Equals(name, "class", StringComparison.OrdinalIgnoreCase)) // merged into the kit's classes
                html.Append(' ').Append(A(name)).Append("=\"").Append(A(value)).Append('"');
        }
    }

    private static void Length(StringBuilder html, WebFieldDefinition field)
    {
        if (field.MinLength is { } min) html.Append(" minlength=\"").Append(min.ToString(CultureInfo.InvariantCulture)).Append('"');
        if (field.MaxLength is { } max) html.Append(" maxlength=\"").Append(max.ToString(CultureInfo.InvariantCulture)).Append('"');
    }
}
