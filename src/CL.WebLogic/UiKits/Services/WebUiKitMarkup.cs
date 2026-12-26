using System.Text;
using CL.WebLogic.Templates.Escaping;
using CL.WebLogic.UiKits.Models;

namespace CL.WebLogic.UiKits.Services;

/// <summary>Writes the elements of a kit.</summary>
internal static class WebUiKitMarkup
{
    /// <summary>Writes <c>&lt;tag class="…" …</c> without the closing <c>&gt;</c>, so the caller can add its own attributes.</summary>
    /// <param name="html">Output.</param>
    /// <param name="part">The part (its default element is used when the kit names none).</param>
    /// <param name="element">The kit's element.</param>
    /// <param name="extraClass">Further classes, after the kit's.</param>
    /// <param name="tag">The element when it is decided by the caller (<c>select</c>, <c>textarea</c>).</param>
    /// <param name="ownRole">The caller writes the role itself, so the kit's is left out (a browser keeps the first of two).</param>
    /// <returns>The element name, for the end tag.</returns>
    public static string Open(StringBuilder html, WebUiKitPart part, WebUiKitElement element, string? extraClass = null, string? tag = null, bool ownRole = false)
    {
        tag ??= element.Tag ?? WebUiKitRules.Parts[part].Tags[0];
        html.Append('<').Append(tag);
        Class(html, element.Class, extraClass);
        Attributes(html, element, ownRole);
        return tag;
    }

    /// <summary>Writes the class attribute, unless there are no classes.</summary>
    public static void Class(StringBuilder html, string? first, string? second)
    {
        var hasFirst = !string.IsNullOrWhiteSpace(first);
        var hasSecond = !string.IsNullOrWhiteSpace(second);
        if (!hasFirst && !hasSecond)
            return;
        html.Append(" class=\"");
        if (hasFirst) html.Append(Encode(first));
        if (hasFirst && hasSecond) html.Append(' ');
        if (hasSecond) html.Append(Encode(second));
        html.Append('"');
    }

    /// <summary>Writes the kit's own attributes.</summary>
    public static void Attributes(StringBuilder html, WebUiKitElement element, bool ownRole = false)
    {
        foreach (var (name, value) in element.Attributes)
        {
            if (ownRole && name == "role")
                continue;
            html.Append(' ').Append(name);
            if (value is not null)
                html.Append("=\"").Append(Encode(value)).Append('"');
        }
    }

    /// <summary>HTML-encodes text for content or attributes.</summary>
    public static string Encode(string? value) => TemplateEncoder.Html.Encode(value ?? string.Empty);
}
