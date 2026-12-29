using CL.WebLogic.Forms.Validation;

namespace CL.WebLogic.Forms.Models;

/// <summary>A form built from a model type: fields in order, steps, id and texts.</summary>
public sealed class WebFormDefinition
{
    private Dictionary<string, WebFieldDefinition>? _byName;

    /// <summary>Form id (from <c>[WebForm]</c> or the type name in kebab-case).</summary>
    public required string Id { get; init; }

    /// <summary>The model type.</summary>
    public required Type ModelType { get; init; }

    /// <summary>Title.</summary>
    public string? Title { get; set; }

    /// <summary>Submit button text. When it is not set, a rendered form uses the localizer's <c>forms.submit</c>.</summary>
    public string SubmitLabel
    {
        get => OwnSubmitLabel ?? WebFormMessages.Defaults["submit"];
        set => OwnSubmitLabel = value;
    }

    /// <summary>The submit button text this form sets itself, if any.</summary>
    internal string? OwnSubmitLabel { get; private set; }

    /// <summary>Fields, ordered.</summary>
    public IReadOnlyList<WebFieldDefinition> Fields { get; set; } = [];

    /// <summary>Wizard steps, ordered (empty for single-step forms).</summary>
    public IReadOnlyList<WebFormStep> Steps { get; set; } = [];

    /// <summary>Apply the anti-bot checks (honeypot, timing).</summary>
    public bool AntiBot { get; set; } = true;

    /// <summary>A field by name.</summary>
    public WebFieldDefinition? Field(string name)
    {
        _byName ??= Fields.ToDictionary(f => f.Name, StringComparer.OrdinalIgnoreCase);
        return _byName.GetValueOrDefault(name);
    }

    /// <summary>
    /// The file field a posted name means (<c>Photo</c>, <c>Lines[2].Photo</c>), when it takes uploads in parts
    /// (<see cref="WebFileRules.InParts"/>) and may be posted; otherwise null.
    /// </summary>
    internal WebFieldDefinition? FileField(string key)
    {
        var definition = this;
        while (true)
        {
            var open = key.IndexOf('[', StringComparison.Ordinal);
            if (open < 0)
                return definition.Field(key) is { Type: WebFieldType.File, ReadOnly: false, File.InParts: true } field ? field : null;
            var close = key.IndexOf("].", open, StringComparison.Ordinal);
            // Digits, as the binder reads them: a template's placeholder is refused before the file is sent, not with the form.
            if (close < 0 || close - open - 1 is < 1 or > 4 || key.AsSpan(open + 1, close - open - 1).ContainsAnyExceptInRange('0', '9') || definition.Field(key[..open])?.Repeater is not { } repeater)
                return null;
            (definition, key) = (repeater, key[(close + 2)..]);
        }
    }

    /// <summary>Fields of a step (all fields when there are no steps).</summary>
    public IEnumerable<WebFieldDefinition> FieldsOf(string? step) =>
        step is null || Steps.Count == 0 ? Fields : Fields.Where(f => string.Equals(f.StepName ?? Steps[0].Name, step, StringComparison.OrdinalIgnoreCase));
}
