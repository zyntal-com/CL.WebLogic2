using System.Collections.Frozen;
using System.Text.RegularExpressions;
using CL.WebLogic.Forms.Models;
using CL.WebLogic.UiKits.Models;

namespace CL.WebLogic.UiKits.Services;

/// <summary>What a UI kit may contain: elements, attributes, class names and sizes. Everything else is refused.</summary>
internal static partial class WebUiKitRules
{
    /// <summary>The format this library reads.</summary>
    public const int SchemaVersion = 1;

    /// <summary>Largest kit file.</summary>
    public const int MaxBytes = 256 * 1024;

    /// <summary>Longest <c>extends</c> chain.</summary>
    public const int MaxChain = 8;

    /// <summary>Deepest element tree.</summary>
    public const int MaxDepth = 8;

    /// <summary>Most elements in one tree.</summary>
    public const int MaxElements = 40;

    private const int MaxClassLength = 2048;
    private const int MaxAttributes = 12;

    private static readonly string[] Blocks = ["div", "section", "span"];
    private static readonly string[] Texts = ["div", "span", "p", "small"];

    /// <summary>A form part: its element, what the kit may use instead, whether it can be left out and which part it follows.</summary>
    /// <param name="Tags">Allowed elements; the first is the default.</param>
    /// <param name="Optional">Null in the kit leaves the element out.</param>
    /// <param name="Shown">Written when the kit does not mention it.</param>
    /// <param name="Fallback">The part it copies when the kit does not mention it.</param>
    /// <param name="PerType">May differ per field type.</param>
    public sealed record Part(string[] Tags, bool Optional = false, bool Shown = true, WebUiKitPart? Fallback = null, bool PerType = true);

    /// <summary>All form parts.</summary>
    public static readonly FrozenDictionary<WebUiKitPart, Part> Parts = new Dictionary<WebUiKitPart, Part>
    {
        [WebUiKitPart.Form] = new(["form"], PerType: false),
        [WebUiKitPart.Summary] = new(Blocks, PerType: false),
        [WebUiKitPart.Field] = new(Blocks),
        [WebUiKitPart.Label] = new(["label"]),
        [WebUiKitPart.Required] = new(["span", "abbr", "small"], Optional: true),
        [WebUiKitPart.Input] = new(["input"]),
        [WebUiKitPart.Wrap] = new(Blocks, Optional: true, Shown: false),
        [WebUiKitPart.InputGroup] = new(Blocks),
        [WebUiKitPart.InputGroupText] = new(["span", "div"]),
        [WebUiKitPart.Prefix] = new(["span", "div"], Fallback: WebUiKitPart.InputGroupText),
        [WebUiKitPart.Suffix] = new(["span", "div"], Fallback: WebUiKitPart.InputGroupText),
        [WebUiKitPart.Check] = new(Blocks, Optional: true),
        [WebUiKitPart.CheckInput] = new(["input"]),
        [WebUiKitPart.CheckMark] = new(["span", "i"], Optional: true, Shown: false),
        [WebUiKitPart.CheckLabel] = new(["label"]),
        [WebUiKitPart.CheckText] = new(["span", "div"], Optional: true, Shown: false),
        [WebUiKitPart.Content] = new(Blocks, Optional: true, Shown: false),
        [WebUiKitPart.Group] = new(["fieldset"]),
        [WebUiKitPart.Legend] = new(["legend"]),
        [WebUiKitPart.Options] = new(Blocks, Optional: true, Shown: false),
        [WebUiKitPart.Help] = new(Texts),
        // The browser writes the same element for errors it finds itself, without knowing the field's type.
        [WebUiKitPart.Error] = new(Texts, PerType: false),
        [WebUiKitPart.Repeater] = new(["fieldset"], Fallback: WebUiKitPart.Group, PerType: false),
        [WebUiKitPart.RepeaterItem] = new(Blocks, PerType: false),
        [WebUiKitPart.Steps] = new(["ol", "ul"], PerType: false),
        [WebUiKitPart.Step] = new(["li"], PerType: false),
        [WebUiKitPart.StepCurrent] = new(["li"], Fallback: WebUiKitPart.Step, PerType: false),
        [WebUiKitPart.StepDone] = new(["li"], Fallback: WebUiKitPart.Step, PerType: false),
        [WebUiKitPart.StepText] = new(["span", "div", "a"], Optional: true, Shown: false, PerType: false),
        [WebUiKitPart.StepTextCurrent] = new(["span", "div", "a"], Optional: true, Shown: false, Fallback: WebUiKitPart.StepText, PerType: false),
        [WebUiKitPart.StepTextDone] = new(["span", "div", "a"], Optional: true, Shown: false, Fallback: WebUiKitPart.StepText, PerType: false),
        [WebUiKitPart.Actions] = new(Blocks, PerType: false),
        [WebUiKitPart.Submit] = new(["button"], PerType: false),
        [WebUiKitPart.Secondary] = new(["button"], PerType: false),
        [WebUiKitPart.Back] = new(["button"], Fallback: WebUiKitPart.Secondary, PerType: false),
        [WebUiKitPart.Add] = new(["button"], Fallback: WebUiKitPart.Secondary, PerType: false),
        [WebUiKitPart.Remove] = new(["button"], Fallback: WebUiKitPart.Secondary, PerType: false)
    }.ToFrozenDictionary();

    /// <summary>Field types that follow another type where the kit does not mention them.</summary>
    public static WebFieldType? BaseType(WebFieldType type) => type switch
    {
        WebFieldType.Switch => WebFieldType.Checkbox,
        WebFieldType.MultiSelect => WebFieldType.Select,
        WebFieldType.RichText => WebFieldType.TextArea,
        _ => null
    };

    /// <summary>Elements allowed in toast, overlay and dialog trees.</summary>
    public static readonly FrozenSet<string> TreeTags = new[]
    {
        "div", "span", "p", "section", "article", "header", "footer", "strong", "em", "b", "i", "small", "h2", "h3", "h4", "h5", "h6", "button", "dialog"
    }.ToFrozenSet(StringComparer.Ordinal);

    /// <summary>Slots by tree.</summary>
    public static readonly FrozenDictionary<string, (string[] Required, string[] Optional)> TreeSlots = new Dictionary<string, (string[], string[])>
    {
        ["toast"] = (["message"], ["close"]),
        ["overlay"] = (["title", "message"], ["close"]),
        ["confirm"] = (["message", "confirm", "cancel"], ["title"])
    }.ToFrozenDictionary(StringComparer.Ordinal);

    /// <summary>Slots that are buttons.</summary>
    public static readonly FrozenSet<string> ButtonSlots = new[] { "close", "confirm", "cancel" }.ToFrozenSet(StringComparer.Ordinal);

    /// <summary>Variants a kit maps to classes (<c>error</c> is the same as <c>danger</c>).</summary>
    public static readonly string[] Variants = ["success", "info", "warning", "danger", "primary", "secondary"];

    private static readonly FrozenSet<string> Roles = new[] { "alert", "status", "group", "presentation", "none", "note", "region" }.ToFrozenSet(StringComparer.Ordinal);

    /// <summary>The JSON name of a part or type.</summary>
    public static string JsonName(Enum value) => char.ToLowerInvariant(value.ToString()[0]) + value.ToString()[1..];

    /// <summary>True for a kit name.</summary>
    public static bool IsName(string? name) => name is not null && Name().IsMatch(name);

    /// <summary>Why a class list is refused, or null.</summary>
    public static string? CheckClass(string value) =>
        value.Length > MaxClassLength ? $"is longer than {MaxClassLength} characters"
        : value.Length > 0 && !IsClassList(value) ? "may only contain class names separated by single spaces, without '<' or control characters"
        : null;

    /// <summary>
    /// Utility frameworks use nearly every character (<c>[&amp;&gt;*]:mt-1</c>, <c>after:content-['*']</c>). That is safe: the
    /// server encodes classes and the browser sets them through the DOM. Refused is what no class name needs: markup's
    /// <c>&lt;</c>, control and format characters, and white space other than one space between names (a browser would split there).
    /// </summary>
    private static bool IsClassList(string value) =>
        value[0] != ' ' && value[^1] != ' ' && !value.Contains("  ", StringComparison.Ordinal)
        && value.All(c => c == ' ' || !(c == '<' || char.IsWhiteSpace(c) || char.IsControl(c) || char.IsSurrogate(c) || char.GetUnicodeCategory(c) == System.Globalization.UnicodeCategory.Format));

    /// <summary>Why an attribute is refused, or null. <paramref name="value"/> null is an attribute without a value.</summary>
    public static string? CheckAttribute(string name, string? value)
    {
        if (name.StartsWith("data-wl-", StringComparison.Ordinal))
            return "is reserved: the library writes data-wl-* attributes";
        if (name == "role")
            return value is not null && Roles.Contains(value) ? null : $"must be one of {string.Join(", ", Roles.Order(StringComparer.Ordinal))}";
        if (name != "switch" && !DataAttribute().IsMatch(name))
            return "is not an allowed attribute (role, switch or data-*)";
        if (value is null)
            return null;
        return !AttributeValue().IsMatch(value) || value.Contains("//", StringComparison.Ordinal) || Scheme().IsMatch(value)
            ? "has a value that is not allowed (plain text up to 200 characters, no markup and no URL)"
            : null;
    }

    /// <summary>Why the number of attributes is refused, or null.</summary>
    public static string? CheckAttributeCount(int count) => count > MaxAttributes ? $"has more than {MaxAttributes} attributes" : null;

    /// <summary>True for an asset path inside the site: relative, no <c>..</c>, no scheme; optionally <c>name:path</c> for a contributed file.</summary>
    public static bool IsAssetPath(string path, string extension) =>
        path.Length <= 300 && AssetPath().IsMatch(path) && !path.Split('/', ':').Any(s => s.StartsWith('.')) && path.EndsWith(extension, StringComparison.OrdinalIgnoreCase);

    /// <summary>True for a CSS custom property name.</summary>
    public static bool IsCssVariable(string value) => CssVariable().IsMatch(value);

    [GeneratedRegex(@"\A[a-z0-9][a-z0-9._-]{0,63}\z", RegexOptions.CultureInvariant, 1000)]
    private static partial Regex Name();

    [GeneratedRegex(@"\Adata-[a-z0-9]+(?:-[a-z0-9]+)*\z", RegexOptions.CultureInvariant, 1000)]
    private static partial Regex DataAttribute();

    [GeneratedRegex(@"\A[A-Za-z0-9 _\-:/.,#()%+]{0,200}\z", RegexOptions.CultureInvariant, 1000)]
    private static partial Regex AttributeValue();

    [GeneratedRegex(@"\A\s*[A-Za-z][A-Za-z0-9+.\-]*:", RegexOptions.CultureInvariant, 1000)]
    private static partial Regex Scheme();

    [GeneratedRegex(@"\A(?:[a-z0-9][a-z0-9._-]{0,63}:)?[A-Za-z0-9_.\-]+(?:/[A-Za-z0-9_.\-]+)*\z", RegexOptions.CultureInvariant, 1000)]
    private static partial Regex AssetPath();

    [GeneratedRegex(@"\A--[a-z0-9]+(?:-[a-z0-9]+)*\z", RegexOptions.CultureInvariant, 1000)]
    private static partial Regex CssVariable();
}
