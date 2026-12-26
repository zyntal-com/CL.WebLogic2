using System.Text.Json.Nodes;

namespace CL.WebLogic.UiKits.Services;

internal sealed partial class WebUiKitReader
{
    /// <summary>What the browser builds: toasts, overlays, the confirm dialog, suggestions, progress and save states.</summary>
    private void Ui(JsonObject ui)
    {
        Fields(ui, "ui", "variants", "toast", "overlay", "confirm", "autocomplete", "progress", "save");
        Variants(ui, "ui");
        Popup(ui, "toast", "container");
        Popup(ui, "overlay");
        Popup(ui, "confirm", "openRootClass");

        if (Object(ui, "autocomplete", "ui") is { } autocomplete)
        {
            const string path = "ui.autocomplete";
            Fields(autocomplete, path, "list", "option", "openClass", "activeClass", "disabledClass");
            Element(autocomplete, "list", path, "ul");
            Element(autocomplete, "option", path, "li");
            Class(autocomplete, "openClass", path);
            Class(autocomplete, "activeClass", path);
            Class(autocomplete, "disabledClass", path);
        }
        foreach (var (name, fields) in new[] { ("progress", (string[])["bar", "active", "done", "failed"]), ("save", ["saving", "saved", "failed"]) })
        {
            if (Object(ui, name, "ui") is not { } classes)
                continue;
            Fields(classes, "ui." + name, fields);
            foreach (var field in fields)
                Class(classes, field, "ui." + name);
        }
    }

    private void Popup(JsonObject ui, string name, params string[] extra)
    {
        if (Object(ui, name, "ui") is not { } popup)
            return;
        var path = "ui." + name;
        Fields(popup, path, ["root", "variants", "openClass", "closingClass", "closeDelay", .. extra]);
        Variants(popup, path);
        Class(popup, "openClass", path);
        Class(popup, "closingClass", path);
        if (extra.Contains("openRootClass"))
            Class(popup, "openRootClass", path);
        if (extra.Contains("container"))
            Element(popup, "container", path, "div", "section");
        if (popup["closeDelay"] is { } delay && !(delay is JsonValue v && v.TryGetValue<int>(out var ms) && ms is >= 0 and <= 2000))
            Error(path + ".closeDelay", "must be a number of milliseconds from 0 to 2000");
        if (popup.ContainsKey("root") && popup["root"] is null)
            Error(path + ".root", "cannot be null; leave it out to use the one of the kit it extends or the built-in one");
        if (Object(popup, "root", path) is not { } root)
            return;

        var slots = new HashSet<string>(StringComparer.Ordinal);
        var count = 0;
        Node(root, path + ".root", name, 1, inButton: false, slots, ref count);
        if (name == "confirm" && root["tag"]?.ToJsonString() != "\"dialog\"")
            Error(path + ".root.tag", "must be dialog");
        foreach (var missing in WebUiKitRules.TreeSlots[name].Required.Where(s => !slots.Contains(s)))
            Error(path + ".root", $"needs an element with \"slot\": \"{missing}\"");
    }

    private void Variants(JsonObject owner, string path)
    {
        if (Object(owner, "variants", path) is not { } variants)
            return;
        Fields(variants, path + ".variants", WebUiKitRules.Variants);
        foreach (var variant in WebUiKitRules.Variants)
            Class(variants, variant, path + ".variants");
    }

    private void Node(JsonObject node, string path, string tree, int depth, bool inButton, HashSet<string> slots, ref int count)
    {
        if (++count > WebUiKitRules.MaxElements || depth > WebUiKitRules.MaxDepth)
        {
            if (count == WebUiKitRules.MaxElements + 1 || depth == WebUiKitRules.MaxDepth + 1)
                Error(path, $"is too large (at most {WebUiKitRules.MaxElements} elements, {WebUiKitRules.MaxDepth} deep)");
            return;
        }
        Fields(node, path, "tag", "class", "attributes", "slot", "variant", "text", "children");
        var tag = String(node, "tag", path) ?? "div";
        if (!WebUiKitRules.TreeTags.Contains(tag))
            Error(path + ".tag", $"'{Shorten(tag)}' is not an allowed element");
        else if (tag == "dialog" && (depth > 1 || tree != "confirm"))
            Error(path + ".tag", "dialog is only for the root of ui.confirm");
        Class(node, "class", path);
        Attributes(node, path);
        Flag(node, "variant", path);
        Text(node, "text", path, 40);

        var slot = String(node, "slot", path);
        if (slot is not null)
        {
            var (required, optional) = WebUiKitRules.TreeSlots[tree];
            if (!required.Contains(slot) && !optional.Contains(slot))
                Error(path + ".slot", $"must be {string.Join(", ", required.Concat(optional))}, not '{Shorten(slot)}'");
            else if (!slots.Add(slot))
                Error(path + ".slot", $"'{slot}' is used twice");
        }
        var isButtonSlot = slot is not null && WebUiKitRules.ButtonSlots.Contains(slot);
        if (isButtonSlot != (tag == "button"))
            Error(path + ".tag", isButtonSlot ? $"must be button for the slot '{slot}'" : "button needs the slot close, confirm or cancel");
        if (inButton && tag == "button")
            Error(path + ".tag", "a button cannot hold another button");

        var children = Array(node, "children", path, WebUiKitRules.MaxElements);
        // The page's own text fills title, message, confirm and cancel; a close button may hold an icon.
        if (slot is not (null or "close") && (children.Count > 0 || node["text"] is not null))
            Error(path, $"the slot '{slot}' is filled with text, so it cannot have text or children");
        for (var i = 0; i < children.Count; i++)
        {
            if (children[i] is JsonObject child)
                Node(child, $"{path}.children[{i}]", tree, depth + 1, inButton || tag == "button", slots, ref count);
            else
                Error($"{path}.children[{i}]", "must be an object");
        }
    }
}
