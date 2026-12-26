using System.ComponentModel.DataAnnotations;
using CL.WebLogic.Forms.Attributes;
using CL.WebLogic.Forms.Models;

namespace Showcase.Forms;

/// <summary>
/// An ordinary form. data-wui="guide" on the page turns it into a conversation; without a script it is simply all there.
/// </summary>
[WebForm(Id = "welcome", SubmitLabel = "Open my shop")]
public sealed class WelcomeForm
{
    /// <summary>Used in the questions that follow.</summary>
    [Required, StringLength(40), WebField(Label = "Your first name", Autocomplete = "given-name")]
    public string? FirstName { get; set; }

    /// <summary>Checked while it is typed, and again when the form is sent.</summary>
    [Required, StringLength(40, MinimumLength = 2), WebField(Label = "The shop's name", Autocomplete = "off")]
    public string? ShopName { get; set; }

    /// <summary>Finds the city.</summary>
    [Required, RegularExpression("[0-9]{4}", ErrorMessage = "A postcode has four digits."), WebField(Label = "Postcode", Autocomplete = "postal-code")]
    public string? Postcode { get; set; }

    /// <summary>Filled by the postcode; can be corrected.</summary>
    [Required, StringLength(60), WebField(Label = "City", Autocomplete = "address-level2")]
    public string? City { get; set; }

    /// <summary>Decides whether the next question is asked.</summary>
    [Required, WebField(WebFieldType.Radio, Label = "What do you sell?"), WebOptions("furniture|Furniture", "food|Food", "clothes|Clothes", "other|Something else")]
    public string? Sells { get; set; }

    /// <summary>Only for food.</summary>
    [WebShowWhen(nameof(Sells), "food"), Required, WebField(WebFieldType.Radio, Label = "Does it have to be kept cold?"), WebOptions("yes|Yes", "some|Some of it", "no|No")]
    public string? Cooling { get; set; }

    /// <summary>Checked for slips of the finger.</summary>
    [Required, EmailAddress, StringLength(120), WebField(Label = "Your e-mail", Autocomplete = "email")]
    public string? Email { get; set; }

    /// <summary>A day with free times.</summary>
    [Required, WebField(Label = "Call me on")]
    public DateOnly? CallOn { get; set; }

    /// <summary>One of its free times.</summary>
    [Required, WebField(Label = "At")]
    public TimeOnly? CallAt { get; set; }
}
