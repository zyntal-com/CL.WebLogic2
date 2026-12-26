namespace CL.WebLogic.UiKits.Models;

/// <summary>The pieces of a form an <see cref="Services.IWebUiKitHandler"/> can write itself.</summary>
public enum WebFormPart
{
    /// <summary>The whole form.</summary>
    Form,
    /// <summary>The error summary.</summary>
    Summary,
    /// <summary>The wizard steps.</summary>
    Steps,
    /// <summary>A field: label, control, help and error in their element.</summary>
    Field,
    /// <summary>A field's label (not for lists of choices, whose legend is part of the control).</summary>
    Label,
    /// <summary>A field's control: the input with its wrapper, prefix and suffix, or the list of choices.</summary>
    Control,
    /// <summary>A field's help text.</summary>
    Help,
    /// <summary>A field's error.</summary>
    Error,
    /// <summary>A repeater with its items.</summary>
    Repeater,
    /// <summary>The buttons.</summary>
    Actions
}
