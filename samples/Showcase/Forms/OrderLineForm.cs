using System.ComponentModel.DataAnnotations;
using CL.WebLogic.Forms.Attributes;

namespace Showcase.Forms;

/// <summary>A product on the order form.</summary>
public sealed class OrderLineForm
{
    /// <summary>What.</summary>
    [Required, StringLength(60)]
    public string? Product { get; set; }

    /// <summary>How many.</summary>
    [Required, Range(1, 999)]
    public int? Quantity { get; set; } = 1;

    /// <summary>For one.</summary>
    [Required, Range(0, 1000000), WebField(Suffix = "kr.")]
    public decimal? Price { get; set; }
}
