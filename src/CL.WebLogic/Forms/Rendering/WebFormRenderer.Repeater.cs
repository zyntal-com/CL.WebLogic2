using System.Globalization;
using CL.WebLogic.Forms.Models;
using CL.WebLogic.UiKits.Models;
using CL.WebLogic.UiKits.Services;

namespace CL.WebLogic.Forms.Rendering;

public sealed partial class WebFormRenderer
{
    private async ValueTask AppendRepeaterAsync(Pass pass, FieldState state)
    {
        var (html, kit, request, field, key) = (pass.Html, pass.Kit, pass.Request, state.Field, state.Key);
        var indexes = new SortedSet<int>();
        foreach (var name in request.Values.Keys)
        {
            if (name.StartsWith(key + "[", StringComparison.Ordinal) && int.TryParse(name.AsSpan(key.Length + 1, Math.Max(0, name.IndexOf(']', key.Length) - key.Length - 1)), out var i))
                indexes.Add(i);
        }
        for (var i = 0; indexes.Count < field.RepeaterMin; i++)
            indexes.Add(i);

        WebUiKitMarkup.Open(html, WebUiKitPart.Repeater, kit.Part(WebUiKitPart.Repeater)!);
        html.Append(" data-wl-field=\"").Append(A(key)).Append("\" data-wl-repeater=\"").Append(A(key))
            .Append("\" data-wl-repeater-min=\"").Append(field.RepeaterMin.ToString(CultureInfo.InvariantCulture))
            .Append("\" data-wl-repeater-max=\"").Append(field.RepeaterMax.ToString(CultureInfo.InvariantCulture)).Append('"');
        AppendShowWhen(html, field, key, pass.Visible);
        html.Append('>');
        WebUiKitMarkup.Open(html, WebUiKitPart.Legend, kit.Part(WebUiKitPart.Legend)!);
        html.Append('>').Append(A(field.Label)).Append("</legend><div data-wl-repeater-items>");
        foreach (var index in indexes.Take(field.RepeaterMax))
            await AppendRepeaterItemAsync(pass, field, $"{key}[{index}].").ConfigureAwait(false);

        html.Append("</div><template data-wl-repeater-template>");
        var blank = pass with
        {
            Request = new WebFormRenderRequest { Definition = request.Definition, ProviderOptions = request.ProviderOptions, HttpContext = request.HttpContext },
            Errors = new WebFormErrors(),
            Visible = _ => true
        };
        await AppendRepeaterItemAsync(blank, field, $"{key}[__index__].").ConfigureAwait(false);
        html.Append("</template>");

        AppendButton(pass, WebUiKitPart.Add, "data-wl-repeater-add", pass.Messages.Template("add"));
        await AppendErrorAsync(pass, state).ConfigureAwait(false);
        html.Append("</fieldset>\n");
    }

    private async ValueTask AppendRepeaterItemAsync(Pass pass, WebFieldDefinition field, string prefix)
    {
        var tag = WebUiKitMarkup.Open(pass.Html, WebUiKitPart.RepeaterItem, pass.Kit.Part(WebUiKitPart.RepeaterItem)!);
        pass.Html.Append(" data-wl-repeater-item>");
        foreach (var child in field.Repeater!.Fields)
            await AppendFieldAsync(pass, child, prefix).ConfigureAwait(false);
        AppendButton(pass, WebUiKitPart.Remove, "data-wl-repeater-remove", pass.Messages.Template("remove"));
        pass.Html.Append("</").Append(tag).Append('>');
    }

    private static void AppendButton(Pass pass, WebUiKitPart part, string hook, string text)
    {
        pass.Html.Append("<button type=\"button\"");
        Styled(pass.Html, pass.Kit.Part(part)!);
        pass.Html.Append(' ').Append(hook).Append('>').Append(A(text)).Append("</button>");
    }
}
