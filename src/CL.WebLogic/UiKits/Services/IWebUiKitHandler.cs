using CL.WebLogic.UiKits.Models;

namespace CL.WebLogic.UiKits.Services;

/// <summary>
/// Code for what a kit file cannot express. It is asked for every part of a form that uses <see cref="Kit"/> (or a kit
/// that extends it) and answers only for the parts it wants to write; everything else keeps the standard markup.
/// <para>Its output is written as it is: encode every value with <c>WebUtility.HtmlEncode</c> or the template encoder.</para>
/// </summary>
public interface IWebUiKitHandler
{
    /// <summary>The kit it belongs to.</summary>
    string Kit { get; }

    /// <summary>The markup of <paramref name="part"/>, or null to leave it to the kit it extends and then <see cref="WebFormPartContext.Standard"/>.</summary>
    ValueTask<string?> RenderAsync(WebFormPart part, WebFormPartContext context, CancellationToken cancellationToken);
}
