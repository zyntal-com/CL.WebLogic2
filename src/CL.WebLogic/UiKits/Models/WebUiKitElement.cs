namespace CL.WebLogic.UiKits.Models;

/// <summary>An element as a UI kit describes it. Checked against the kit rules, so it is safe to write (HTML-encoded).</summary>
/// <param name="Tag">Element name (null = the part's own element).</param>
/// <param name="Class">CSS classes.</param>
/// <param name="Attributes">Extra attributes; a null value is an attribute without a value.</param>
public sealed record WebUiKitElement(string? Tag, string Class, IReadOnlyList<KeyValuePair<string, string?>> Attributes)
{
    /// <summary>An element without classes or attributes.</summary>
    public static WebUiKitElement Empty { get; } = new(null, "", []);
}
