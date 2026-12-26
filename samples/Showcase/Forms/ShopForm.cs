using System.ComponentModel.DataAnnotations;
using CL.WebLogic.Forms.Attributes;
using CL.WebLogic.Forms.Models;

namespace Showcase.Forms;

/// <summary>Three steps. Earlier steps travel in a protected token; the last one checks everything again.</summary>
[WebForm(Id = "shop", SubmitLabel = "Finish")]
public sealed class ShopForm
{
    /// <summary>Step 1.</summary>
    [WebStep("shop", Title = "Shop", Order = 1), Required, StringLength(30, MinimumLength = 2), WebField(Label = "The shop's name")]
    public string? ShopName { get; set; }

    /// <summary>Step 2.</summary>
    [WebStep("owner", Title = "Owner", Order = 2), Required, EmailAddress, WebField(Label = "The owner's e-mail", Autocomplete = "off")]
    public string? Owner { get; set; }

    /// <summary>Step 3.</summary>
    [WebStep("goal", Title = "Goal", Order = 3), Range(50, 1000), WebField(WebFieldType.Range, Label = "Goal for a month, in thousands")]
    public int Goal { get; set; } = 400;
}
