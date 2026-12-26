using System.ComponentModel.DataAnnotations;
using CL.WebLogic.Forms.Attributes;
using CL.WebLogic.Forms.Models;
using CL.WebLogic.Forms.Uploads;

namespace Showcase.Forms;

/// <summary>An order as people fill it in. The rules run in the browser and again on the server.</summary>
[WebForm(Id = "order", SubmitLabel = "Save order")]
public sealed class OrderForm
{
    /// <summary>Which order is edited; 0 for a new one. Not posted: the address says it.</summary>
    [WebIgnore]
    public int Number { get; set; }

    /// <summary>What it is about.</summary>
    [Required, StringLength(60, MinimumLength = 3), WebField(Placeholder = "Autumn delivery", Help = "Shown on the invoice")]
    public string? Title { get; set; }

    /// <summary>Suggestions while typing; only customers the shop has.</summary>
    [Required, WebField(WebFieldType.Autocomplete, Help = "Start typing: Birk, Fjord, Lund…"), WebOptions(Provider = "customers")]
    public string? Customer { get; set; }

    /// <summary>Where it is.</summary>
    [Required, WebField(WebFieldType.Select), WebOptions("Draft", "Open", "Overdue", "Paid")]
    public string? Status { get; set; } = "Open";

    /// <summary>Our select with search and ticks.</summary>
    [WebField(WebFieldType.MultiSelect), WebOptions("gift|Gift", "fragile|Fragile", "express|Express", "export|Export", "sample|Sample", "return|Return")]
    public List<string> Labels { get; set; } = [];

    /// <summary>Our calendar.</summary>
    [Required, WebField(Label = "Deliver on")]
    public DateOnly? DeliverOn { get; set; }

    /// <summary>Optional.</summary>
    [WebField(Label = "Time (optional)")]
    public TimeOnly? Time { get; set; }

    /// <summary>One of three.</summary>
    [Required, WebField(WebFieldType.Radio), WebOptions("post|Post", "van|Our own van", "pickup|Picked up")]
    public string? Shipping { get; set; } = "post";

    /// <summary>A slider.</summary>
    [Range(0, 50), WebField(WebFieldType.Range, Label = "Discount in %")]
    public int Discount { get; set; }

    /// <summary>Shows the next field.</summary>
    [WebField(WebFieldType.Switch, Label = "Wrap it as a gift")]
    public bool Gift { get; set; }

    /// <summary>Only asked for a gift.</summary>
    [WebShowWhen(nameof(Gift), "true"), WebField(WebFieldType.Color, Label = "Ribbon")]
    public string? Ribbon { get; set; } = "#c2410c";

    /// <summary>One to eight products.</summary>
    [WebRepeater(Min = 1, Max = 8), WebField(Label = "Products")]
    public List<OrderLineForm> Lines { get; set; } = [];

    /// <summary>Sent in parts while the rest is filled in, and checked by their bytes. The sample only looks at it; see IWebUploadSink for keeping files.</summary>
    [WebFile(InParts = true, Extensions = ".pdf,.png,.jpg,.jpeg", MaxBytes = 200 * 1024 * 1024, MaxFiles = 3, MaxTotalBytes = 400 * 1024 * 1024, MaxWidth = 12000, MaxHeight = 12000)]
    [WebField(Label = "Drawings and purchase orders", Help = "Up to 3 PDFs or pictures, 200 MB each. Drop them here; they are sent while you fill in the rest.")]
    public List<WebUploadedFile> Attachments { get; set; } = [];

    /// <summary>For the packers.</summary>
    [DataType(DataType.MultilineText), StringLength(500)]
    public string? Note { get; set; }
}
