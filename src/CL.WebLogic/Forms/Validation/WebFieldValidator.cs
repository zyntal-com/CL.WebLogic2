using System.ComponentModel.DataAnnotations;
using System.Globalization;
using System.Text.RegularExpressions;
using CL.WebLogic.Forms.Models;
using CL.WebLogic.Forms.Services;
using CL.WebLogic.Forms.Uploads;
using Microsoft.Extensions.Primitives;

namespace CL.WebLogic.Forms.Validation;

/// <summary>
/// Applies the field rules to a bound model: required, lengths (in characters, like the
/// browser), ranges, patterns (1 s timeout), e-mail/URL/phone/colour formats, equality and any other
/// DataAnnotations attribute, then <see cref="IValidatableObject"/>. Repeaters recurse.
/// </summary>
public sealed partial class WebFieldValidator
{
    private static readonly TimeSpan PatternTimeout = TimeSpan.FromSeconds(1);
    private readonly WebFormMessages _messages;
    private readonly System.Collections.Concurrent.ConcurrentDictionary<string, Regex> _patterns = new(StringComparer.Ordinal);

    /// <summary>Creates the validator.</summary>
    public WebFieldValidator(WebFormMessages messages) => _messages = messages ?? throw new ArgumentNullException(nameof(messages));

    /// <summary>
    /// Validates the visible <paramref name="fields"/> of <paramref name="model"/>. Repeater items are keyed
    /// <c>{field}[0]</c>, <c>{field}[1]</c>, ... in list order; for a model bound from posted values use the overload
    /// that takes them, so the keys are the posted indexes.
    /// </summary>
    public void Validate(WebFormDefinition definition, IEnumerable<WebFieldDefinition> fields, object model, Func<string, bool> isVisible, WebFormErrors errors, string prefix = "") =>
        Validate(definition, fields, model, isVisible, errors, null, prefix);

    /// <summary>
    /// Validates the visible <paramref name="fields"/> of a model bound from <paramref name="values"/>: repeater items
    /// keep the indexes they were posted with (<c>{field}[7].Name</c>), the same keys the binder, the show-when
    /// conditions, the upload checks and the rendered form use.
    /// </summary>
    public void Validate(WebFormDefinition definition, IEnumerable<WebFieldDefinition> fields, object model, Func<string, bool> isVisible, WebFormErrors errors,
        IReadOnlyDictionary<string, StringValues>? values, string prefix = "")
    {
        ArgumentNullException.ThrowIfNull(model);
        foreach (var field in fields)
        {
            var key = prefix + field.Name;
            if (!isVisible(key) || errors.Has(key))
                continue;
            var value = field.Property.GetValue(model);
            ValidateValue(definition, field, model, value, key, errors);

            if (field.Repeater is not null && value is System.Collections.IEnumerable items)
            {
                var list = items.Cast<object?>().ToList();
                var indexes = WebFormBinder.ItemIndexes(field, key, values, list.Count);
                for (var i = 0; i < list.Count; i++)
                {
                    if (list[i] is { } item)
                        Validate(field.Repeater, field.Repeater.Fields, item, isVisible, errors, values, $"{key}[{indexes[i]}].");
                }
            }
        }

        if (model is IValidatableObject validatable && !errors.Any)
        {
            foreach (var result in validatable.Validate(new ValidationContext(model)))
            {
                var members = result.MemberNames.ToList();
                if (members.Count == 0) errors.Add(prefix.TrimEnd('.'), result.ErrorMessage ?? _messages.Format("invalid", definition.Title ?? definition.Id));
                foreach (var member in members) errors.Add(prefix + member, result.ErrorMessage ?? _messages.Format("invalid", member));
            }
        }
    }

    private void ValidateValue(WebFormDefinition definition, WebFieldDefinition field, object model, object? value, string key, WebFormErrors errors)
    {
        if (field.Repeater is not null)
        {
            var count = value is System.Collections.ICollection items ? items.Count : 0;
            if (count < field.RepeaterMin) errors.Add(key, _messages.Format("repeaterMin", field.Label, field.RepeaterMin));
            if (count > field.RepeaterMax) errors.Add(key, _messages.Format("repeaterMax", field.Label, field.RepeaterMax));
        }

        if (IsEmpty(field, value))
        {
            if (field.Required)
                errors.Add(key, field.RequiredMessage?.Replace("{0}", field.Label, StringComparison.Ordinal) ?? _messages.Format("required", field.Label));
            // An unticked box is empty for "required", but it is a value: the other rules may still refuse it.
            if (field.Required || value is not bool)
                return;
        }

        if (value is string text)
        {
            var length = text.EnumerateRunes().Count();
            if (field.MinLength is { } min && length < min) errors.Add(key, _messages.Format("minLength", field.Label, min));
            if (field.MaxLength is { } max && length > max) errors.Add(key, _messages.Format("maxLength", field.Label, max));
            if (field.Type == WebFieldType.Email && !Email().IsMatch(text)) errors.Add(key, _messages.Format("email", field.Label));
            if (field.Type == WebFieldType.Url && !IsHttpUrl(text)) errors.Add(key, _messages.Format("url", field.Label));
            if (field.Type == WebFieldType.Tel && !Phone().IsMatch(text)) errors.Add(key, _messages.Format("tel", field.Label));
            if (field.Type == WebFieldType.Color && !Colour().IsMatch(text)) errors.Add(key, _messages.Format("color", field.Label));
            if (field.Pattern is not null)
            {
                try
                {
                    if (!PatternRegex(field.Pattern).IsMatch(text))
                        errors.Add(key, field.PatternMessage ?? _messages.Format("pattern", field.Label));
                }
                catch (RegexMatchTimeoutException)
                {
                    errors.Add(key, _messages.Format("timeout", field.Label));
                }
            }
        }

        if (value is false && field.Required && field.Min == "true")
        {
            // "Must be true", asked with radio buttons or a select: "at least true" would help nobody.
            errors.Add(key, field.RequiredMessage?.Replace("{0}", field.Label, StringComparison.Ordinal) ?? _messages.Format("required", field.Label));
        }
        else if (value is IComparable comparable && value is not string)
        {
            if (field.Min is not null && WebValueConverter.TryConvert(field.Min, field.ValueType, out var min) && min is not null && comparable.CompareTo(min) < 0)
                errors.Add(key, _messages.Format("min", field.Label, field.Min));
            if (field.Max is not null && WebValueConverter.TryConvert(field.Max, field.ValueType, out var max) && max is not null && comparable.CompareTo(max) > 0)
                errors.Add(key, _messages.Format("max", field.Label, field.Max));
        }

        if (field.EqualTo is not null && definition.Field(field.EqualTo) is { } other && !Equals(other.Property.GetValue(model), value))
            errors.Add(key, _messages.Format("equalTo", field.Label, other.Label));

        foreach (var attribute in field.Validators)
        {
            var result = attribute.GetValidationResult(value, new ValidationContext(model) { MemberName = field.Name, DisplayName = field.Label });
            if (result != ValidationResult.Success)
                errors.Add(key, result?.ErrorMessage ?? _messages.Format("invalid", field.Label));
        }
    }

    /// <summary>Empty for the "required" rule: null, blank text, empty lists, an unchecked checkbox, no file.</summary>
    public static bool IsEmpty(WebFieldDefinition field, object? value) => value switch
    {
        null => true,
        string s => string.IsNullOrWhiteSpace(s),
        bool b => field.IsCheck && !b,
        WebUploadedFile => false,
        System.Collections.ICollection c => c.Count == 0,
        _ => false
    };

    // Patterns come from the model's attributes, so the set is small and fixed; parse each once.
    private Regex PatternRegex(string pattern) =>
        _patterns.GetOrAdd(pattern, static p => new Regex("^(?:" + p + ")$", RegexOptions.CultureInvariant, PatternTimeout));

    private static bool IsHttpUrl(string text) =>
        Uri.TryCreate(text, UriKind.Absolute, out var uri) && (uri.Scheme == Uri.UriSchemeHttp || uri.Scheme == Uri.UriSchemeHttps);

    [GeneratedRegex(@"^[^\s@<>"",;]+@[^\s@<>"",;.]+(\.[^\s@<>"",;.]+)+$", RegexOptions.CultureInvariant, 1000)]
    private static partial Regex Email();

    // What <input type="color"> posts. \z: "$" would let a line break through.
    [GeneratedRegex(@"^#[0-9a-fA-F]{6}\z", RegexOptions.CultureInvariant, 1000)]
    private static partial Regex Colour();

    [GeneratedRegex(@"^\+?[0-9 ()\-.]{3,32}$", RegexOptions.CultureInvariant, 1000)]
    private static partial Regex Phone();
}
