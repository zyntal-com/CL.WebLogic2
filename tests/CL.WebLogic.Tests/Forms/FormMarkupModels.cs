using System.ComponentModel.DataAnnotations;
using CL.WebLogic.Forms.Attributes;
using CL.WebLogic.Forms.Models;
using CL.WebLogic.Forms.Uploads;

namespace CL.WebLogic.Tests.Forms;

/// <summary>Every field type once (the repeater holds the ones that behave differently inside an item).</summary>
[WebForm(Id = "all-types", Title = "All types", SubmitLabel = "Save")]
public sealed class AllTypesForm
{
    [Required, StringLength(40, MinimumLength = 2), WebField(Placeholder = "Your name", Help = "As on your card")]
    public string? Text { get; set; }

    [WebField(WebFieldType.TextArea, Help = "Markdown is fine"), StringLength(200)]
    public string? TextArea { get; set; }

    [Required, EmailAddress, WebField(Autocomplete = "email")]
    public string? Email { get; set; }

    [Required, DataType(DataType.Password)]
    public string? Password { get; set; }

    [Range(1, 10), WebField(Step = "0.5")]
    public decimal? Number { get; set; }

    [WebField(WebFieldType.Range, Help = "Drag it"), Range(0, 100)]
    public int Range { get; set; }

    public DateOnly? Date { get; set; }

    public TimeOnly? Time { get; set; }

    public DateTime? DateTimeLocal { get; set; }

    [WebField(WebFieldType.Color)]
    public string? Color { get; set; }

    [Phone]
    public string? Tel { get; set; }

    [Url]
    public string? Url { get; set; }

    [WebField(WebFieldType.Hidden)]
    public string? Hidden { get; set; }

    [Required, WebField(Help = "Read them first", Label = "I accept the terms")]
    public bool Checkbox { get; set; }

    [Required, WebOptions("red|Red", "green|Green"), WebField(Help = "Pick any")]
    public List<string> CheckboxList { get; set; } = [];

    [Required, WebField(WebFieldType.Radio), WebOptions("s|Small", "l|Large")]
    public string? Radio { get; set; }

    [Required, WebOptions("a|Alpha", "b|Beta"), WebField(Placeholder = "Pick one")]
    public string? Select { get; set; }

    [WebField(WebFieldType.MultiSelect), WebOptions("x|Ex", "y|Why")]
    public List<string> MultiSelect { get; set; } = [];

    [WebField(WebFieldType.Autocomplete), WebOptions(Provider = "cities")]
    public string? Autocomplete { get; set; }

    [WebField(WebFieldType.RichText)]
    public string? RichText { get; set; }

    [WebFile(Extensions = ".png", MaxFiles = 2)]
    public List<WebUploadedFile> File { get; set; } = [];

    [WebField(ReadOnly = true)]
    public string? Locked { get; set; }

    [WebShowWhen(nameof(Select), "a")]
    public string? OnlyForAlpha { get; set; }

    [WebRepeater(Min = 1, Max = 3)]
    public List<AllTypesItem> Repeater { get; set; } = [];
}

/// <summary>A repeater item.</summary>
public sealed class AllTypesItem
{
    [Required, WebField(Help = "Name of the item")]
    public string? Name { get; set; }

    public bool Active { get; set; }

    [WebField(WebFieldType.Radio), WebOptions("1|One", "2|Two")]
    public string? Kind { get; set; }
}

/// <summary>Three steps, so one is done, one current and one to come.</summary>
[WebForm(Id = "three-steps")]
public sealed class ThreeStepForm
{
    [WebStep("one", Title = "One", Order = 1), Required]
    public string? First { get; set; }

    [WebStep("two", Title = "Two", Order = 2), Required]
    public string? Second { get; set; }

    [WebStep("three", Title = "Three", Order = 3)]
    public string? Third { get; set; }
}
