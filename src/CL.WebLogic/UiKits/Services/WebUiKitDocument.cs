using System.Text.Json;
using System.Text.Json.Nodes;
using CL.WebLogic.Forms.Models;
using CL.WebLogic.Runtime.Services;
using CL.WebLogic.UiKits.Models;

namespace CL.WebLogic.UiKits.Services;

/// <summary>A checked kit file, and how files merge into a <see cref="WebUiKit"/>.</summary>
internal sealed record WebUiKitDocument(string Name, string? Extends, string Source, JsonObject Json)
{
    /// <summary>Builds the kit from its files, nearest first (this kit, the one it extends, …).</summary>
    public static WebUiKit Build(IReadOnlyList<WebUiKitDocument> chain)
    {
        var merged = new JsonObject();
        for (var i = chain.Count - 1; i >= 0; i--)
            Merge(merged, chain[i].Json);

        var form = merged["form"] as JsonObject ?? [];
        var layout = merged["layout"] as JsonObject ?? [];
        var assets = merged["assets"] as JsonObject ?? [];
        var types = new WebFieldType?[] { null }.Concat(Enum.GetValues<WebFieldType>().Cast<WebFieldType?>()).ToArray();
        var client = Client(merged, form, [.. chain.Select(c => c.Name)]);
        return new WebUiKit(chain[0].Name, [.. chain.Select(c => c.Name)], chain[0].Source,
            [.. types.Select(t => Parts(form, t))], [.. types.Select(t => Layout(form, t))])
        {
            InvalidClass = Text(form, "invalid") ?? "",
            InvalidFieldClass = Text(form, "invalidField") ?? "",
            SubmitFirst = Text(form, "actionsOrder") == "submit-first",
            WidgetClass = Text(layout, "widget") ?? "",
            WidgetAreaClass = Text(layout, "widgetArea") ?? "",
            DashboardClass = Text(layout, "dashboard") ?? "",
            DashboardZoneClass = Text(layout, "dashboardZone") ?? "",
            Styles = [.. (assets["styles"] as JsonArray ?? []).Select(s => s!.GetValue<string>())],
            Scripts = [.. (assets["scripts"] as JsonArray ?? []).Select(s => new WebUiKitScript(s!["path"]!.GetValue<string>(), s["type"]!.GetValue<string>() == "module"))],
            Client = client.All,
            ClientForm = client.Form
        };
    }

    /// <summary>
    /// Objects merge field by field and null is kept (it leaves an element out or removes a class); lists and element
    /// trees are replaced as a whole, since merging them by position would be a guess.
    /// </summary>
    private static void Merge(JsonObject target, JsonObject source)
    {
        foreach (var (name, value) in source)
        {
            if (name != "root" && value is JsonObject from && target[name] is JsonObject into)
                Merge(into, from);
            else
                target[name] = value?.DeepClone();
        }
    }

    private static WebUiKitElement?[] Parts(JsonObject form, WebFieldType? type)
    {
        var parts = new WebUiKitElement?[Enum.GetValues<WebUiKitPart>().Length];
        foreach (var part in Enum.GetValues<WebUiKitPart>())
            parts[(int)part] = Find(form, type, part);
        return parts;
    }

    private static WebUiKitElement? Find(JsonObject form, WebFieldType? type, WebUiKitPart part)
    {
        var name = WebUiKitRules.JsonName(part);
        for (var t = type; t is { } current; t = WebUiKitRules.BaseType(current))
        {
            if (form["types"]?[WebUiKitRules.JsonName(current)]?["parts"] is JsonObject own && own.TryGetPropertyValue(name, out var typed))
            {
                // A type refines the general part: classes replace, an element or attribute it does not mention stays.
                if (typed is null || form["parts"]?[name] is not JsonObject general)
                    return Element(typed);
                var refined = (JsonObject)general.DeepClone();
                Merge(refined, (JsonObject)typed);
                return Element(refined);
            }
        }
        if (form["parts"] is JsonObject parts && parts.TryGetPropertyValue(name, out var value))
            return Element(value);
        var rule = WebUiKitRules.Parts[part];
        return rule.Fallback is { } fallback ? Find(form, type, fallback) : rule.Shown ? WebUiKitElement.Empty : null;
    }

    private static WebUiKitElement? Element(JsonNode? node)
    {
        if (node is not JsonObject element)
            return null;
        var attributes = (element["attributes"] as JsonObject ?? [])
            .Where(a => a.Value is not null)
            .Select(a => KeyValuePair.Create(a.Key, a.Value!.GetValueKind() == JsonValueKind.String ? a.Value.GetValue<string>() : null))
            .ToArray();
        return new WebUiKitElement(Text(element, "tag"), Text(element, "class") ?? "", attributes);
    }

    private static WebUiKitFieldLayout Layout(JsonObject form, WebFieldType? type)
    {
        string? Value(string name)
        {
            for (var t = type; t is { } current; t = WebUiKitRules.BaseType(current))
            {
                if (form["types"]?[WebUiKitRules.JsonName(current)] is JsonObject own && own.ContainsKey(name))
                    return Text(own, name);
            }
            return Text(form, name);
        }

        return new WebUiKitFieldLayout
        {
            LabelAfter = Value("labelPosition") == "after",
            CheckLabel = Value("checkLabelPosition") ?? "after",
            HelpBefore = Value("helpPosition") == "before",
            ErrorAfterControl = Value("errorPosition") == "after-control",
            ErrorBeforeControl = Value("errorPosition") == "before-control",
            RequiredMarker = Value("requiredMarker") ?? "*",
            ValueVariable = Value("valueVariable")
        };
    }

    private static (Dictionary<string, object?> All, Dictionary<string, object?> Form) Client(JsonObject merged, JsonObject form, string[] chain)
    {
        // Elements, not nodes: a JsonNode is not safe to read from several requests at once.
        static object? Freeze(JsonNode? node) => node is null ? null : JsonSerializer.SerializeToElement(node, WebJson.Default);
        var ui = merged["ui"] as JsonObject ?? [];
        var formPart = new Dictionary<string, object?>
        {
            ["name"] = merged["name"]!.GetValue<string>(),
            ["chain"] = chain,
            ["invalid"] = Text(form, "invalid") ?? "",
            ["invalidField"] = Text(form, "invalidField") ?? "",
            ["error"] = Freeze(form["parts"]?["error"]),
            ["summary"] = Freeze(form["parts"]?["summary"]),
            ["autocomplete"] = Freeze(ui["autocomplete"])
        };
        var all = new Dictionary<string, object?>(formPart);
        foreach (var name in (string[])["variants", "toast", "overlay", "confirm", "progress", "save"])
            all[name] = Freeze(ui[name]);
        return (all, formPart);
    }

    private static string? Text(JsonObject owner, string name) => owner[name] is JsonValue value ? value.GetValue<string>() : null;
}
