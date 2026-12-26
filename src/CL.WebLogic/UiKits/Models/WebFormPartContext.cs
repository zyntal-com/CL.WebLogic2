using CL.WebLogic.Forms.Models;
using CL.WebLogic.Forms.Rendering;
using Microsoft.Extensions.Primitives;

namespace CL.WebLogic.UiKits.Models;

/// <summary>What an <see cref="Services.IWebUiKitHandler"/> gets for one part of a form.</summary>
public sealed class WebFormPartContext
{
    /// <summary>The form's kit.</summary>
    public required WebUiKit Kit { get; init; }

    /// <summary>What is being rendered.</summary>
    public required WebFormRenderRequest Request { get; init; }

    /// <summary>
    /// The standard markup of this part, already encoded. Return it with something around it, or replace it: whatever
    /// replaces it must keep the ids, names, <c>aria-*</c> and <c>data-wl-*</c> attributes in it, which the client and the
    /// binding rely on (and, for <see cref="WebFormPart.Form"/>, the hidden security fields).
    /// </summary>
    public required string Standard { get; init; }

    /// <summary>The field (null for the parts of the form itself).</summary>
    public WebFieldDefinition? Field { get; init; }

    /// <summary>The field's full name, such as <c>Lines[2].Product</c>.</summary>
    public string Key { get; init; } = "";

    /// <summary>The id of the field's input.</summary>
    public string Id { get; init; } = "";

    /// <summary>The id its error element must have.</summary>
    public string ErrorId { get; init; } = "";

    /// <summary>The field's values. Never write a password back.</summary>
    public StringValues Values { get; init; }

    /// <summary>The field's errors.</summary>
    public IReadOnlyList<string> Errors { get; init; } = [];
}
