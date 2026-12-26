using System.Collections.Frozen;
using System.Text;
using System.Text.Json;
using CL.WebLogic.Forms.Models;
using CL.WebLogic.Runtime.Services;
using CL.WebLogic.Templates.Escaping;
using CL.WebLogic.Templates.Rendering;
using CL.WebLogic.UiKits.Models;
using CL.WebLogic.UiKits.Services;
using Microsoft.Extensions.Primitives;

namespace CL.WebLogic.Forms.Rendering;

public sealed partial class WebFormRenderer
{
    private static readonly FrozenDictionary<WebFieldType, string> FieldTemplatePaths =
        Enum.GetValues<WebFieldType>().ToDictionary(t => t, t => "forms/fields/" + t.ToString().ToLowerInvariant()).ToFrozenDictionary();

    private async ValueTask AppendFieldAsync(Pass pass, WebFieldDefinition field, string prefix)
    {
        var key = prefix + field.Name;
        pass.Request.Values.TryGetValue(key, out var values);
        if (field.Type == WebFieldType.Hidden)
        {
            Hidden(pass.Html, key, values.Count > 0 ? values[0] ?? "" : "");
            return;
        }
        var state = new FieldState
        {
            Field = field,
            Key = key,
            Id = pass.FormId + "-" + IdPart(key),
            ErrorId = "wl-err-" + pass.FormId + "-" + IdPart(key),
            Values = values,
            Errors = pass.Errors.For(key),
            Layout = pass.Kit.Layout(field.Type),
            // One precomputed path per field type: no per-field ToString/ToLowerInvariant/concat allocations.
            Template = FieldTemplatePaths.TryGetValue(field.Type, out var path) && _services.Templates?.Exists(path) == true ? path : null
        };
        var start = pass.Html.Length;
        if (field.Repeater is not null)
        {
            await AppendRepeaterAsync(pass, state).ConfigureAwait(false);
            await OverrideAsync(pass, WebFormPart.Repeater, start, state).ConfigureAwait(false);
            return;
        }

        var html = pass.Html;
        var tag = WebUiKitMarkup.Open(html, WebUiKitPart.Field, pass.Kit.Part(WebUiKitPart.Field, field.Type)!, state.Invalid ? pass.Kit.InvalidFieldClass : null);
        html.Append(" data-wl-field=\"").Append(A(key)).Append('"');
        AppendShowWhen(html, field, key, pass.Visible);
        html.Append('>');

        var control = await ControlAsync(pass, state).ConfigureAwait(false);
        if (await ThemedAsync(pass, state, control).ConfigureAwait(false) is { } themed)
            html.Append(themed);
        else
            await AppendFieldPartsAsync(pass, state, control).ConfigureAwait(false);
        html.Append("</").Append(tag).Append(">\n");
        await OverrideAsync(pass, WebFormPart.Field, start, state).ConfigureAwait(false);
    }

    /// <summary>Label, control, help and error in the kit's order. The label of a checkbox or a list is part of its control.</summary>
    private static async ValueTask AppendFieldPartsAsync(Pass pass, FieldState state, string control)
    {
        var (html, layout, field) = (pass.Html, state.Layout, state.Field);
        var labelled = !field.IsCheck && field.Type is not (WebFieldType.Radio or WebFieldType.CheckboxList);
        if (labelled && !layout.LabelAfter)
            await AppendLabelAsync(pass, state).ConfigureAwait(false);
        if (state.HasContent)
        {
            html.Append(control); // help and error are inside, next to the label
            return;
        }
        var choices = field.Type is WebFieldType.Radio or WebFieldType.CheckboxList; // they have what comes before inside
        if (layout.HelpBefore && !choices)
            await AppendHelpAsync(pass, state).ConfigureAwait(false);
        if (layout.ErrorBeforeControl && !choices)
            await AppendErrorAsync(pass, state).ConfigureAwait(false);
        html.Append(control);
        if (layout.ErrorAfterControl)
            await AppendErrorAsync(pass, state).ConfigureAwait(false);
        if (labelled && layout.LabelAfter)
            await AppendLabelAsync(pass, state).ConfigureAwait(false);
        if (!layout.HelpBefore)
            await AppendHelpAsync(pass, state).ConfigureAwait(false);
        if (!layout.ErrorAfterControl && !layout.ErrorBeforeControl)
            await AppendErrorAsync(pass, state).ConfigureAwait(false);
    }

    private static async ValueTask AppendLabelAsync(Pass pass, FieldState state)
    {
        var (html, start) = (pass.Html, pass.Html.Length);
        WebUiKitMarkup.Open(html, WebUiKitPart.Label, pass.Kit.Part(WebUiKitPart.Label, state.Field.Type)!);
        html.Append(" for=\"").Append(A(state.Id)).Append("\">");
        AppendLabelText(html, pass.Kit, state);
        html.Append("</label>");
        await OverrideAsync(pass, WebFormPart.Label, start, state).ConfigureAwait(false);
    }

    private static void AppendLabelText(StringBuilder html, WebUiKit kit, FieldState state)
    {
        html.Append(A(state.Field.Label));
        if (!state.Field.Required || kit.Part(WebUiKitPart.Required, state.Field.Type) is not { } marker || state.Layout.RequiredMarker.Length == 0)
            return;
        html.Append(' ');
        var tag = WebUiKitMarkup.Open(html, WebUiKitPart.Required, marker);
        html.Append(" aria-hidden=\"true\">").Append(A(state.Layout.RequiredMarker)).Append("</").Append(tag).Append('>');
    }

    private static async ValueTask AppendHelpAsync(Pass pass, FieldState state)
    {
        if (string.IsNullOrEmpty(state.Field.Help))
            return;
        var (html, start) = (pass.Html, pass.Html.Length);
        var tag = WebUiKitMarkup.Open(html, WebUiKitPart.Help, pass.Kit.Part(WebUiKitPart.Help, state.Field.Type)!);
        html.Append(" id=\"").Append(A(state.Id)).Append("-help\">").Append(A(state.Field.Help)).Append("</").Append(tag).Append('>');
        await OverrideAsync(pass, WebFormPart.Help, start, state).ConfigureAwait(false);
    }

    private static async ValueTask AppendErrorAsync(Pass pass, FieldState state)
    {
        if (!state.Invalid)
            return;
        var (html, start) = (pass.Html, pass.Html.Length);
        var tag = WebUiKitMarkup.Open(html, WebUiKitPart.Error, pass.Kit.Part(WebUiKitPart.Error)!);
        html.Append(" id=\"").Append(A(state.ErrorId)).Append("\" data-wl-error=\"").Append(A(state.Key)).Append("\">")
            .Append(A(string.Join(' ', state.Errors))).Append("</").Append(tag).Append('>');
        await OverrideAsync(pass, WebFormPart.Error, start, state).ConfigureAwait(false);
    }

    private static void AppendShowWhen(StringBuilder html, WebFieldDefinition field, string key, Func<string, bool> visible)
    {
        if (field.ShowWhen is null)
            return;
        html.Append(" data-wl-show-when=\"").Append(A(JsonSerializer.Serialize(new { field = field.ShowWhen.Field, values = field.ShowWhen.Values }, WebJson.Default))).Append('"');
        if (!visible(key))
            html.Append(" hidden");
    }

    /// <summary>A theme override (<c>forms/fields/{type}.html</c>) for the field's inner markup, or null. It wins over the kit.</summary>
    private async ValueTask<string?> ThemedAsync(Pass pass, FieldState state, string control)
    {
        var field = state.Field;
        if (state.Template is not { } path || _services.Templates is not { } templates)
            return null;
        var model = new Dictionary<string, object?>
        {
            ["name"] = state.Key,
            ["id"] = state.Id,
            ["label"] = field.Label,
            ["help"] = field.Help,
            ["required"] = field.Required,
            ["value"] = field.Type == WebFieldType.Password ? "" : state.Value,
            ["errors"] = state.Errors,
            ["errorId"] = state.ErrorId,
            ["control"] = new WebHtml(control),
            ["kit"] = pass.Kit.Name
        };
        return await templates.RenderAsync(new TemplateRenderRequest { TemplatePath = path, Model = model, HttpContext = pass.Request.HttpContext, IgnoreLayout = true }, pass.CancellationToken).ConfigureAwait(false);
    }

    /// <summary>A field being rendered.</summary>
    private sealed record FieldState
    {
        public required WebFieldDefinition Field { get; init; }
        public required string Key { get; init; }
        public required string Id { get; init; }
        public required string ErrorId { get; init; }
        public required StringValues Values { get; init; }
        public required IReadOnlyList<string> Errors { get; init; }
        public required WebUiKitFieldLayout Layout { get; init; }

        /// <summary>The theme's template for this field, or null.</summary>
        public string? Template { get; init; }

        public bool Themed => Template is not null;

        /// <summary>The kit puts label, help and error of this checkbox in one element (set while the control is written).</summary>
        public bool HasContent { get; set; }

        public bool Invalid => Errors.Count > 0;
        public string Value => Values.Count > 0 ? Values[0] ?? "" : "";
        public string DescribedBy => (string.IsNullOrEmpty(Field.Help), Invalid) switch
        {
            (false, true) => $"{Id}-help {ErrorId}",
            (false, false) => Id + "-help",
            (true, true) => ErrorId,
            _ => ""
        };
    }
}
