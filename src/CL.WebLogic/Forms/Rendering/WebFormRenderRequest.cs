using CL.WebLogic.Forms.Models;
using CL.WebLogic.UiKits.Models;
using Microsoft.AspNetCore.Http;
using Microsoft.Extensions.Primitives;

namespace CL.WebLogic.Forms.Rendering;

/// <summary>What to render.</summary>
public sealed class WebFormRenderRequest
{
    /// <summary>The form.</summary>
    public required WebFormDefinition Definition { get; init; }

    /// <summary>The request (CSRF token, anti-bot timestamp).</summary>
    public HttpContext? HttpContext { get; init; }

    /// <summary>The UI kit (default: the site's kit).</summary>
    public WebUiKit? Kit { get; init; }

    /// <summary>What a wizard needs to render its next steps the same way (from <see cref="Services.WebFormService"/>).</summary>
    public string? OptionsToken { get; init; }

    /// <summary>Form action (default: the current path).</summary>
    public string? Action { get; init; }

    /// <summary>Values to show.</summary>
    public IReadOnlyDictionary<string, StringValues> Values { get; init; } = new Dictionary<string, StringValues>();

    /// <summary>Errors to show.</summary>
    public WebFormErrors? Errors { get; init; }

    /// <summary>Wizard step to render.</summary>
    public int StepIndex { get; init; }

    /// <summary>Wizard state token.</summary>
    public string? WizardToken { get; init; }

    /// <summary>Submit button text override.</summary>
    public string? SubmitLabel { get; init; }

    /// <summary>Extra CSS class on the form element.</summary>
    public string? CssClass { get; init; }

    /// <summary>
    /// Options loaded from providers, by <see cref="OptionsKey"/>: the field name for a top-level field,
    /// <c>{repeater}.{field}</c> for a field of a repeater item (so a top-level <c>Country</c> and a repeater's
    /// <c>Country</c> keep their own options).
    /// </summary>
    public IReadOnlyDictionary<string, IReadOnlyList<WebFieldOption>> ProviderOptions { get; init; } = new Dictionary<string, IReadOnlyList<WebFieldOption>>();

    /// <summary>The <see cref="ProviderOptions"/> key of a field key: item indexes removed (<c>Lines[3].Country</c> → <c>Lines.Country</c>).</summary>
    public static string OptionsKey(string fieldKey)
    {
        ArgumentNullException.ThrowIfNull(fieldKey);
        if (!fieldKey.Contains('[', StringComparison.Ordinal))
            return fieldKey;
        var builder = new System.Text.StringBuilder(fieldKey.Length);
        var depth = 0;
        foreach (var c in fieldKey)
        {
            if (c == '[') depth++;
            else if (c == ']' && depth > 0) depth--;
            else if (depth == 0) builder.Append(c);
        }
        return builder.ToString();
    }
}
