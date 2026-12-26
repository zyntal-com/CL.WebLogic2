using System.Text.Json;
using System.Text.Json.Nodes;
using System.Text.RegularExpressions;
using CL.WebLogic.Forms.Models;
using CL.WebLogic.Tests.Forms;
using CL.WebLogic.UiKits.Models;
using CL.WebLogic.UiKits.Services;

namespace CL.WebLogic.Tests.UiKits;

/// <summary>The kit files that ship: the built-in one, the samples and the published schema.</summary>
public sealed partial class WebUiKitFilesTests
{
    private static readonly string Root = RepoFiles.Root;

    public static TheoryData<string> SampleKits() =>
        [.. Directory.EnumerateFiles(Path.Combine(Root, "samples", "ui-kits"), "*.uikit.json").Select(f => Path.GetFileName(f)[..^".uikit.json".Length]).Order(StringComparer.Ordinal)];

    [Theory, MemberData(nameof(SampleKits))]
    public void Every_class_of_a_sample_kit_exists_in_its_css(string kit)
    {
        var stylesheet = kit == "bootstrap5"
            ? "samples/StarterWebsite/theme/assets/vendor/bootstrap/bootstrap.min.css"
            : "samples/ui-kits/" + (string)JsonNode.Parse(File.ReadAllText(FormTestServices.KitFile(kit)))!["assets"]!["styles"]![0]!;
        var css = File.ReadAllText(Path.Combine(Root, stylesheet)) + File.ReadAllText(Path.Combine(Root, "src/CL.WebLogic/Client/src/weblogic.css"));
        var known = ClassNames().Matches(css).Select(m => Unescape(m.Groups[1].Value)).ToHashSet(StringComparer.Ordinal);
        known.UnionWith(["wl-form", "wl-widget", "wl-widget-area"]); // hooks for the app's own styles

        var used = Classes(JsonNode.Parse(File.ReadAllText(FormTestServices.KitFile(kit)))!).SelectMany(c => c.Split(' ', StringSplitOptions.RemoveEmptyEntries)).Distinct().ToList();

        Assert.True(used.Count > 30, $"found only {used.Count} classes");
        Assert.DoesNotContain(used, c => !known.Contains(c));
    }

    [Fact]
    public void Bootstrap6_marks_up_checks_switches_and_sliders_its_own_way()
    {
        var kit = FormTestServices.Kits().Find("bootstrap6")!;
        Assert.Null(kit.Part(WebUiKitPart.Check, WebFieldType.Checkbox));
        Assert.Equal("check", kit.Part(WebUiKitPart.CheckInput, WebFieldType.CheckboxList)!.Class);
        Assert.Equal("radio", kit.Part(WebUiKitPart.CheckInput, WebFieldType.Radio)!.Class);
        Assert.Equal("switch", kit.Part(WebUiKitPart.Wrap, WebFieldType.Switch)!.Class);
        Assert.Equal("--bs-range-fill", kit.Layout(WebFieldType.Range).ValueVariable);
    }

    [Fact]
    public void The_library_names_no_framework()
    {
        var names = new Regex(@"bootstrap[ -]?\d|bootstrap's|\btailwind|\bbulma\b|data-bs-|--bs-|\bbtn-|text-bg-|\bform-control\b|\bmaterialize|\bfomantic", RegexOptions.IgnoreCase);
        var hits = Directory.EnumerateFiles(Path.Combine(Root, "src"), "*.*", SearchOption.AllDirectories)
            .Where(f => !Regex.IsMatch(f, @"[\\/](bin|obj)[\\/]") && Path.GetExtension(f) is ".cs" or ".js" or ".ts" or ".css" or ".json" or ".html" or ".csproj") // the package readme may say which kits exist
            .Where(f => !Regex.IsMatch(f, @"[\\/](bin|obj)[\\/]"))
            .SelectMany(f => File.ReadLines(f).Select((line, i) => (File: Path.GetRelativePath(Root, f), Line: i + 1, Text: line)))
            .Where(l => names.IsMatch(l.Text))
            .Select(l => $"{l.File}:{l.Line}: {l.Text.Trim()}").ToList();
        Assert.Empty(hits);
    }

    [Fact]
    public void The_published_schema_knows_the_same_fields_as_the_reader()
    {
        using var schema = JsonDocument.Parse(File.ReadAllText(Path.Combine(Root, "src/CL.WebLogic/UiKits/uikit.schema.json")));
        var defs = schema.RootElement.GetProperty("$defs");
        string[] Names(JsonElement e) => [.. e.GetProperty("properties").EnumerateObject().Select(p => p.Name).Order(StringComparer.Ordinal)];

        Assert.Equal(Enum.GetValues<WebUiKitPart>().Select(p => WebUiKitRules.JsonName(p)).Order(StringComparer.Ordinal), Names(defs.GetProperty("parts")));
        Assert.Equal(Enum.GetValues<WebUiKitPart>().Where(p => WebUiKitRules.Parts[p].PerType).Select(p => WebUiKitRules.JsonName(p)).Order(StringComparer.Ordinal), Names(defs.GetProperty("typeParts")));
        Assert.Equal(Enum.GetValues<WebFieldType>().Where(t => t is not (WebFieldType.Hidden or WebFieldType.Repeater)).Select(t => WebUiKitRules.JsonName(t)).Order(StringComparer.Ordinal), Names(defs.GetProperty("types")));
        Assert.Equal(WebUiKitRules.Variants.Order(StringComparer.Ordinal), Names(defs.GetProperty("variants")));
        Assert.Equal(WebUiKitRules.TreeTags.Order(StringComparer.Ordinal), defs.GetProperty("node").GetProperty("properties").GetProperty("tag").GetProperty("enum").EnumerateArray().Select(e => e.GetString()!).Order(StringComparer.Ordinal));

        // Every object the schema describes is one the reader takes: a file with all of them is valid but for the values.
        foreach (var part in WebUiKitRules.Parts)
        {
            var property = defs.GetProperty("parts").GetProperty("properties").GetProperty(WebUiKitRules.JsonName(part.Key));
            var tags = property.GetProperty("anyOf").EnumerateArray().First(a => a.TryGetProperty("properties", out _)).GetProperty("properties").GetProperty("tag").GetProperty("enum");
            Assert.Equal(part.Value.Tags, tags.EnumerateArray().Select(e => e.GetString()!));
            Assert.Equal(part.Value.Optional, property.GetProperty("anyOf").EnumerateArray().Any(a => a.TryGetProperty("type", out var t) && t.GetString() == "null"));
        }
    }

    /// <summary>Every class value in a kit: parts and named classes as text, and "class" anywhere.</summary>
    private static IEnumerable<string> Classes(JsonNode node, string name = "", bool classes = false)
    {
        switch (node)
        {
            case JsonObject o when name is not ("attributes" or "assets"):
                foreach (var (key, value) in o.Where(p => p.Value is not null))
                {
                    foreach (var c in Classes(value!, key, classes || name is "parts" or "variants" or "layout" or "progress" or "save" or "autocomplete"))
                        yield return c;
                }
                break;
            case JsonArray a when name != "assets":
                foreach (var c in a.SelectMany(i => Classes(i!, name)))
                    yield return c;
                break;
            case JsonValue v when v.TryGetValue<string>(out var text) && name is not ("tag" or "slot" or "text" or "data-x")
                && (classes || name is "class" or "invalid" or "invalidField" or "container" or "openClass" or "closingClass" or "openRootClass"):
                yield return text;
                break;
        }
    }

    /// <summary>A class name as CSS escapes it: <c>\31 2</c> is "12", <c>\:</c> is ":".</summary>
    private static string Unescape(string name) => Regex.Replace(Regex.Replace(name, @"\\([0-9a-fA-F]{1,6}) ?", m => char.ConvertFromUtf32(Convert.ToInt32(m.Groups[1].Value, 16))), @"\\(.)", "$1");

    [GeneratedRegex(@"\.((?:[A-Za-z_-]|\\[0-9a-fA-F]{1,6} ?|\\.)(?:[\w-]|[^\x00-\x7F]|\\[0-9a-fA-F]{1,6} ?|\\.)*)")]
    private static partial Regex ClassNames();
}
