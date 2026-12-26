namespace CL.WebLogic.UiKits.Models;

/// <summary>
/// The elements of a form a UI kit can style (<c>form.parts</c> in the kit file, in camelCase). The library always
/// writes ids, names, <c>aria-*</c> and <c>data-wl-*</c> itself; a kit sets the element, its classes and a few attributes.
/// </summary>
public enum WebUiKitPart
{
    /// <summary>The form element.</summary>
    Form,
    /// <summary>The error summary above the fields.</summary>
    Summary,
    /// <summary>A field: label, control, help and error.</summary>
    Field,
    /// <summary>A field's label.</summary>
    Label,
    /// <summary>The marker after the label of a required field.</summary>
    Required,
    /// <summary>The input, select or textarea.</summary>
    Input,
    /// <summary>An element around the input alone (left out unless the kit sets it).</summary>
    Wrap,
    /// <summary>The element around a field with a prefix or suffix.</summary>
    InputGroup,
    /// <summary>A prefix or suffix.</summary>
    InputGroupText,
    /// <summary>A prefix (default: as <see cref="InputGroupText"/>).</summary>
    Prefix,
    /// <summary>A suffix (default: as <see cref="InputGroupText"/>).</summary>
    Suffix,
    /// <summary>The element around one checkbox, switch or radio button and its label.</summary>
    Check,
    /// <summary>A checkbox, switch or radio button.</summary>
    CheckInput,
    /// <summary>An empty element right after that input, for frameworks that draw the box or the switch with it (left out unless the kit sets it).</summary>
    CheckMark,
    /// <summary>The label of a checkbox, switch or radio button.</summary>
    CheckLabel,
    /// <summary>An element around the text in the label of a checkbox, switch or radio button (left out unless the kit sets it).</summary>
    CheckText,
    /// <summary>An element around the label, help and error of a single checkbox or switch (left out unless the kit sets it).</summary>
    Content,
    /// <summary>The fieldset of a list of choices.</summary>
    Group,
    /// <summary>The legend of a fieldset.</summary>
    Legend,
    /// <summary>An element around the choices of a list (left out unless the kit sets it).</summary>
    Options,
    /// <summary>Help text.</summary>
    Help,
    /// <summary>A field's error.</summary>
    Error,
    /// <summary>The fieldset of a repeater (default: as <see cref="Group"/>).</summary>
    Repeater,
    /// <summary>One repeater item.</summary>
    RepeaterItem,
    /// <summary>The list of wizard steps.</summary>
    Steps,
    /// <summary>A wizard step still to come.</summary>
    Step,
    /// <summary>The current wizard step (default: as <see cref="Step"/>).</summary>
    StepCurrent,
    /// <summary>A completed wizard step (default: as <see cref="Step"/>).</summary>
    StepDone,
    /// <summary>An element around a step's title (left out unless the kit sets it).</summary>
    StepText,
    /// <summary>The same for the current step (default: as <see cref="StepText"/>).</summary>
    StepTextCurrent,
    /// <summary>The same for a completed step (default: as <see cref="StepText"/>).</summary>
    StepTextDone,
    /// <summary>The row of buttons.</summary>
    Actions,
    /// <summary>The submit button.</summary>
    Submit,
    /// <summary>Other buttons.</summary>
    Secondary,
    /// <summary>The wizard's back button (default: as <see cref="Secondary"/>).</summary>
    Back,
    /// <summary>A repeater's add button (default: as <see cref="Secondary"/>).</summary>
    Add,
    /// <summary>A repeater item's remove button (default: as <see cref="Secondary"/>).</summary>
    Remove
}
