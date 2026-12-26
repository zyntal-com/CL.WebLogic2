namespace CL.WebLogic.UiKits.Models;

/// <summary>How the elements of a field are ordered.</summary>
public sealed record WebUiKitFieldLayout
{
    /// <summary>The label comes after the control (floating labels).</summary>
    public bool LabelAfter { get; init; }

    /// <summary>Where the label of a checkbox, switch or radio button goes: <c>after</c>, <c>before</c> or <c>around</c> the input.</summary>
    public string CheckLabel { get; init; } = "after";

    /// <summary>The help text comes before the control.</summary>
    public bool HelpBefore { get; init; }

    /// <summary>The error comes right after the control instead of last.</summary>
    public bool ErrorAfterControl { get; init; }

    /// <summary>The error comes right before the control instead of last.</summary>
    public bool ErrorBeforeControl { get; init; }

    /// <summary>Text that marks a required field.</summary>
    public string RequiredMarker { get; init; } = "*";

    /// <summary>CSS custom property the client keeps at a slider's position (0 to 1), or null.</summary>
    public string? ValueVariable { get; init; }
}
