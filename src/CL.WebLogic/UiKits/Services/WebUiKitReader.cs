using System.Text.Json;
using System.Text.Json.Nodes;
using CL.WebLogic.Forms.Models;
using CL.WebLogic.UiKits.Models;

namespace CL.WebLogic.UiKits.Services;

/// <summary>
/// Reads and checks a kit file (<c>*.uikit.json</c>). Unknown fields, markup, event handlers and URLs are refused, and
/// every problem is reported at once with its path. The result is the file's own content with class shorthands expanded
/// (<c>"x"</c> becomes <c>{ "class": "x" }</c>), ready to be merged with the kit it extends.
/// </summary>
internal sealed partial class WebUiKitReader
{
    private readonly List<string> _errors = [];

    /// <summary>Reads <paramref name="json"/>.</summary>
    /// <exception cref="WebUiKitException">The kit is not valid.</exception>
    public static WebUiKitDocument Read(string json, string source)
    {
        ArgumentNullException.ThrowIfNull(json);
        if (json.Length > WebUiKitRules.MaxBytes)
            throw new WebUiKitException(source, [$"is larger than {WebUiKitRules.MaxBytes / 1024} KB"]);
        var reader = new WebUiKitReader();
        JsonObject root;
        try
        {
            var options = new JsonDocumentOptions { CommentHandling = JsonCommentHandling.Skip, AllowTrailingCommas = true, MaxDepth = 32, AllowDuplicateProperties = false };
            root = JsonNode.Parse(json, documentOptions: options) as JsonObject ?? throw new WebUiKitException(source, ["must be a JSON object"]);
            reader.Root(root);
        }
        // Text that is not valid UTF-16 (half a surrogate pair) only shows when it is read.
        catch (Exception ex) when (ex is JsonException or InvalidOperationException or ArgumentException)
        {
            throw new WebUiKitException(source, [.. reader._errors, ex.Message]);
        }
        if (reader._errors.Count > 0)
            throw new WebUiKitException(source, reader._errors);
        return new WebUiKitDocument(root["name"]!.GetValue<string>(), root["extends"]?.GetValue<string>(), source, root);
    }

    private void Root(JsonObject root)
    {
        Fields(root, "", "$schema", "schemaVersion", "name", "extends", "description", "form", "ui", "layout", "assets");
        if (root["schemaVersion"] is not JsonValue version || !version.TryGetValue<int>(out var number))
            Error("schemaVersion", $"is required and must be a number (this version reads {WebUiKitRules.SchemaVersion})");
        else if (number != WebUiKitRules.SchemaVersion)
            Error("schemaVersion", $"is {number}; this version reads {WebUiKitRules.SchemaVersion}");
        String(root, "$schema", "");
        String(root, "description", "");
        foreach (var field in (string[])["name", "extends"])
        {
            var value = String(root, field, "");
            if (value is null ? field == "name" && root[field] is null : !WebUiKitRules.IsName(value))
                Error(field, "must be 1 to 64 lower-case letters, digits, '.', '-' or '_', starting with a letter or digit");
        }
        if (root["extends"] is JsonValue && root["name"] is JsonValue && JsonNode.DeepEquals(root["name"], root["extends"]))
            Error("extends", "names the kit itself");

        if (Object(root, "form", "") is { } form)
            Form(form);
        if (Object(root, "ui", "") is { } ui)
            Ui(ui);
        if (Object(root, "layout", "") is { } layout)
        {
            Fields(layout, "layout", "widget", "widgetArea", "dashboard", "dashboardZone");
            foreach (var (key, _) in layout)
                Class(layout, key, "layout");
        }
        if (Object(root, "assets", "") is { } assets)
            Assets(assets);
    }

    private void Form(JsonObject form)
    {
        const string path = "form";
        string[] layout = ["requiredMarker", "labelPosition", "checkLabelPosition", "helpPosition", "errorPosition", "valueVariable"];
        Fields(form, path, ["parts", "types", "invalid", "invalidField", "actionsOrder", .. layout]);
        Class(form, "invalid", path);
        Class(form, "invalidField", path);
        Choice(form, "actionsOrder", path, "back-first", "submit-first");
        Layout(form, path);
        if (Object(form, "parts", path) is { } parts)
            Parts(parts, path + ".parts", perType: false);
        if (Object(form, "types", path) is not { } types)
            return;

        var names = Enum.GetValues<WebFieldType>().Where(t => t is not (WebFieldType.Hidden or WebFieldType.Repeater)).Select(t => WebUiKitRules.JsonName(t)).ToArray();
        Fields(types, path + ".types", names);
        foreach (var name in names)
        {
            var typePath = $"{path}.types.{name}";
            if (Object(types, name, path + ".types") is not { } type)
                continue;
            Fields(type, typePath, ["parts", .. layout]);
            Layout(type, typePath);
            if (Object(type, "parts", typePath) is { } typeParts)
                Parts(typeParts, typePath + ".parts", perType: true);
        }
    }

    private void Layout(JsonObject owner, string path)
    {
        Choice(owner, "labelPosition", path, "before", "after");
        Choice(owner, "checkLabelPosition", path, "after", "before", "around");
        Choice(owner, "helpPosition", path, "after", "before");
        Choice(owner, "errorPosition", path, "last", "after-control", "before-control");
        Text(owner, "requiredMarker", path, 20);
        if (String(owner, "valueVariable", path) is { } variable && !WebUiKitRules.IsCssVariable(variable))
            Error(path + ".valueVariable", "must be a CSS custom property such as --range-value");
    }

    private void Parts(JsonObject parts, string path, bool perType)
    {
        var known = WebUiKitRules.Parts.ToDictionary(p => WebUiKitRules.JsonName(p.Key), p => p.Value, StringComparer.Ordinal);
        foreach (var name in parts.Select(p => p.Key).ToList())
        {
            var at = $"{path}.{name}";
            if (!known.TryGetValue(name, out var rule))
                Error(at, $"is not a part ({string.Join(", ", known.Keys.Order(StringComparer.Ordinal))})");
            else if (perType && !rule.PerType)
                Error(at, "is the same for every field type: set it in form.parts");
            else if (parts[name] is null)
            {
                if (!rule.Optional)
                    Error(at, "cannot be left out");
            }
            else
            {
                Element(parts, name, path, rule.Tags);
            }
        }
    }

    private void Assets(JsonObject assets)
    {
        Fields(assets, "assets", "styles", "scripts");
        const string rule = "must be a theme asset path (or name:path for a plugin's file) inside the site ending in ";
        for (var (list, i) = (Array(assets, "styles", "assets", 20), 0); i < list.Count; i++)
        {
            if (!(list[i] is JsonValue v && v.TryGetValue<string>(out var path) && WebUiKitRules.IsAssetPath(path, ".css")))
                Error($"assets.styles[{i}]", rule + ".css");
        }
        for (var (list, i) = (Array(assets, "scripts", "assets", 20), 0); i < list.Count; i++)
        {
            var at = $"assets.scripts[{i}]";
            if (list[i] is not JsonObject script)
            {
                Error(at, "must be an object with path and type");
                continue;
            }
            Fields(script, at, "path", "type");
            if (String(script, "path", at) is not { } path || !(WebUiKitRules.IsAssetPath(path, ".js") || WebUiKitRules.IsAssetPath(path, ".mjs")))
                Error(at + ".path", rule + ".js or .mjs");
            Choice(script, "type", at, "module", "classic");
            if (script["type"] is null)
                Error(at + ".type", "is required: module or classic");
        }
    }

    // ── Values ──────────────────────────────────────────────────────────────

    /// <summary>An element: its classes as text, or an object with tag, class and attributes. Rewritten to the object form.</summary>
    private void Element(JsonObject owner, string name, string path, params string[] tags)
    {
        var at = $"{path}.{name}";
        if (owner[name] is JsonValue)
            owner[name] = new JsonObject { ["class"] = owner[name]!.DeepClone() };
        if (owner[name] is not JsonObject element)
        {
            if (owner[name] is not null)
                Error(at, "must be class names or an object with tag, class and attributes");
            return;
        }
        Fields(element, at, "tag", "class", "attributes");
        if (String(element, "tag", at) is { } tag && !tags.Contains(tag, StringComparer.Ordinal))
            Error(at + ".tag", $"must be {string.Join(" or ", tags)}, not '{Shorten(tag)}'");
        Class(element, "class", at);
        Attributes(element, at);
    }

    private void Attributes(JsonObject owner, string path)
    {
        if (Object(owner, "attributes", path) is not { } attributes)
            return;
        if (WebUiKitRules.CheckAttributeCount(attributes.Count) is { } count)
            Error(path + ".attributes", count);
        foreach (var (name, node) in attributes)
        {
            var at = $"{path}.attributes.{Shorten(name)}";
            string? value = null;
            // null removes an inherited attribute; true is an attribute without a value.
            if (node is not (null or JsonValue) || (node is JsonValue v && !v.TryGetValue(out value) && !(v.TryGetValue<bool>(out var flag) && flag)))
                Error(at, "must be text, true or null");
            else if (WebUiKitRules.CheckAttribute(name, value) is { } problem && (node is not null || problem.StartsWith("is ", StringComparison.Ordinal)))
                Error(at, problem);
        }
    }

    private void Class(JsonObject owner, string name, string path)
    {
        if (String(owner, name, path) is { } value && WebUiKitRules.CheckClass(value) is { } problem)
            Error(Join(path, name), problem);
    }

    private void Text(JsonObject owner, string name, string path, int max)
    {
        if (String(owner, name, path) is { } value && (value.Length > max || value.Any(c => char.IsControl(c) || c is '<' or '>' or '&')))
            Error(Join(path, name), $"must be plain text of at most {max} characters");
    }

    private void Choice(JsonObject owner, string name, string path, params string[] values)
    {
        if (String(owner, name, path) is { } value && !values.Contains(value, StringComparer.Ordinal))
            Error(Join(path, name), $"must be {string.Join(" or ", values)}, not '{Shorten(value)}'");
    }

    private bool Flag(JsonObject owner, string name, string path)
    {
        if (owner[name] is null)
            return false;
        if (owner[name] is JsonValue value && value.TryGetValue<bool>(out var flag))
            return flag;
        Error(Join(path, name), "must be true or false");
        return false;
    }

    private string? String(JsonObject owner, string name, string path)
    {
        if (owner[name] is null)
            return null;
        if (owner[name] is JsonValue value && value.TryGetValue<string>(out var text))
            return text;
        Error(Join(path, name), "must be text");
        return null;
    }

    private JsonObject? Object(JsonObject owner, string name, string path)
    {
        if (owner[name] is null or JsonObject)
            return owner[name] as JsonObject;
        Error(Join(path, name), "must be an object");
        return null;
    }

    private JsonArray Array(JsonObject owner, string name, string path, int max)
    {
        if (owner[name] is JsonArray array)
        {
            if (array.Count <= max)
                return array;
            Error(Join(path, name), $"has more than {max} entries");
        }
        else if (owner[name] is not null)
        {
            Error(Join(path, name), "must be a list");
        }
        return [];
    }

    private void Fields(JsonObject owner, string path, params string[] known)
    {
        foreach (var (name, _) in owner)
        {
            if (!known.Contains(name, StringComparer.Ordinal))
                Error(Join(path, Shorten(name)), "is not a known field");
        }
    }

    private void Error(string path, string message) => _errors.Add($"{path}: {message}");

    private static string Join(string path, string name) => path.Length == 0 ? name : path + "." + name;

    private static string Shorten(string value) => value.Length <= 60 ? value : value[..60] + "…";
}
