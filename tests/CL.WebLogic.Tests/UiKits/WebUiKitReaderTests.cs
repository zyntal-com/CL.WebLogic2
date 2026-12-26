using CL.WebLogic.Forms.Models;
using CL.WebLogic.Tests.Forms;
using CL.WebLogic.UiKits.Models;
using CL.WebLogic.UiKits.Services;

namespace CL.WebLogic.Tests.UiKits;

public sealed class WebUiKitReaderTests
{
    private static WebUiKitRegistry Registry(params string[] kits) =>
        new([.. kits.Select((k, i) => WebUiKitSource.Json(k, $"kit{i}.json"))], [], FormTestServices.Config());

    private static string Kit(string body, string name = "test") => $$"""{ "schemaVersion": 1, "name": "{{name}}", {{body}} }""";

    private static string Problems(string json) => string.Join("\n", Assert.Throws<WebUiKitException>(() => Registry(json)).Errors);

    [Fact]
    public void Reads_parts_as_classes_or_elements_and_leaves_out_nulls()
    {
        var kit = Registry(Kit("""
            "form": {
              "invalid": "bad",
              "parts": { "label": "a b", "help": { "tag": "small", "class": "h", "attributes": { "data-x": "1", "data-flag": true } }, "check": null },
              "types": { "select": { "parts": { "input": "sel" } }, "checkbox": { "parts": { "check": "box" }, "checkLabelPosition": "around" } }
            }
            """)).Find("test")!;

        Assert.Equal("a b", kit.Part(WebUiKitPart.Label)!.Class);
        var help = kit.Part(WebUiKitPart.Help)!;
        Assert.Equal("small", help.Tag);
        Assert.Equal([KeyValuePair.Create<string, string?>("data-x", "1"), KeyValuePair.Create<string, string?>("data-flag", null)], help.Attributes);
        Assert.Null(kit.Part(WebUiKitPart.Check, WebFieldType.Radio));
        Assert.Equal("box", kit.Part(WebUiKitPart.Check, WebFieldType.Checkbox)!.Class);
        Assert.Equal("box", kit.Part(WebUiKitPart.Check, WebFieldType.Switch)!.Class); // a switch follows the checkbox
        Assert.Equal("sel", kit.Part(WebUiKitPart.Input, WebFieldType.MultiSelect)!.Class);
        Assert.Equal("around", kit.Layout(WebFieldType.Switch).CheckLabel);
        Assert.Null(kit.Part(WebUiKitPart.Wrap));
        Assert.NotNull(kit.Part(WebUiKitPart.Error)); // needed, so written even without classes
    }

    [Fact]
    public void Extends_merges_field_by_field_whatever_the_order_of_registration()
    {
        var registry = Registry(
            Kit(""" "extends": "base", "form": { "parts": { "input": "c-input", "help": { "tag": "p" }, "required": null } }, "assets": { "styles": ["c.css"] } """, "child"),
            Kit(""" "form": { "invalid": "bad", "parts": { "input": "b-input", "label": "b-label", "help": "b-help", "required": "b-req" } }, "assets": { "styles": ["b.css"] } """, "base"));
        var kit = registry.Find("child")!;

        Assert.Equal(["child", "base"], kit.Chain);
        Assert.Equal("c-input", kit.Part(WebUiKitPart.Input)!.Class);
        Assert.Equal("b-label", kit.Part(WebUiKitPart.Label)!.Class);
        Assert.Equal(("p", "b-help"), (kit.Part(WebUiKitPart.Help)!.Tag, kit.Part(WebUiKitPart.Help)!.Class));
        Assert.Null(kit.Part(WebUiKitPart.Required));
        Assert.Equal("bad", kit.InvalidClass);
        Assert.Equal(["c.css"], kit.Styles);
        Assert.Equal("b-input", registry.Find("base")!.Part(WebUiKitPart.Input)!.Class);
    }

    [Fact]
    public void Extends_circles_and_missing_kits_are_named()
    {
        var circle = Assert.Throws<WebUiKitException>(() => Registry(Kit(""" "extends": "b" """, "a"), Kit(""" "extends": "a" """, "b")));
        Assert.Contains("a → b → a", circle.Message);
        Assert.Contains("extends: the kit 'nope' is not registered", Problems(Kit(""" "extends": "nope" """)));
        Assert.Contains("extends: names the kit itself", Problems(Kit(""" "extends": "test" """)));
        var deep = Enumerable.Range(0, 10).Select(i => Kit(i == 9 ? "\"description\": \"\"" : $"\"extends\": \"k{i + 1}\"", "k" + i)).ToArray();
        Assert.Contains("more than 8 kits deep", Assert.Throws<WebUiKitException>(() => Registry(deep)).Message);
    }

    [Fact]
    public void Names_the_file_and_every_wrong_field()
    {
        var error = Assert.Throws<WebUiKitException>(() => Registry("""
            { "schemaVersion": 2, "name": "Bad Name", "colour": 1, "form": { "parts": { "lable": "x", "label": null }, "labelPosition": "left" } }
            """));
        Assert.Equal("kit0.json", error.KitSource);
        Assert.Contains("kit0.json", error.Message);
        foreach (var field in new[] { "schemaVersion: is 2", "name: must be", "colour: is not a known field", "form.parts.lable: is not a part", "form.parts.label: cannot be left out", "form.labelPosition: must be before or after, not 'left'" })
            Assert.Contains(field, error.Message);
    }

    [Fact]
    public void Problems_of_several_files_are_reported_together()
    {
        var error = Assert.Throws<WebUiKitException>(() => Registry(Kit("\"a\": 1", "one"), Kit("\"b\": 1", "two")));
        Assert.Contains("kit0.json: a:", error.Message);
        Assert.Contains("kit1.json: b:", error.Message);
    }

    [Theory]
    [InlineData("""{ "schemaVersion": 1, "name": "test", """)]
    [InlineData("""[]""")]
    [InlineData("""{ "schemaVersion": 1, "name": "test", "name": "other" }""")]
    [InlineData("""{ "name": "test" }""")]
    [InlineData("""{ "schemaVersion": 1 }""")]
    [InlineData("""{ "schemaVersion": 1, "name": null }""")]
    [InlineData("""{ "schemaVersion": 1, "name": "test", "form": [] }""")]
    [InlineData("""{ "schemaVersion": 1, "name": "test", "form": { "parts": { "label": 5 } } }""")]
    [InlineData("""{ "schemaVersion": 1, "name": "test", "ui": { "toast": { "root": "x" } } }""")]
    [InlineData("""{ "schemaVersion": 1, "name": "test", "assets": { "styles": "x.css" } }""")]
    [InlineData("""{ "schemaVersion": 1, "name": "test", "assets": { "scripts": [{ "path": "x.js", "type": null }] } }""")]
    [InlineData("{ \"schemaVersion\": 1, \"name\": \"plain\\n\" }")] // a second "plain" in every list
    [InlineData("{ \"schemaVersion\": 1, \"name\": \"test\", \"extends\": \"plain\\n\" }")]
    [InlineData("{ \"schemaVersion\": 1, \"name\": \"test\", \"description\": \"\\ud800\" }")] // half a surrogate pair
    [InlineData("{ \"schemaVersion\": 1, \"name\": \"test\", \"\\ud800\": 1 }")]
    public void Refuses_files_of_the_wrong_shape(string json) => Assert.Throws<WebUiKitException>(() => Registry(json));

    [Theory] // markup, script and URLs, in every place that takes a value
    [InlineData("\"form\": { \"parts\": { \"label\": \"a\\\"><script>\" } }", "form.parts.label.class")]
    [InlineData("\"form\": { \"parts\": { \"field\": { \"tag\": \"script\" } } }", "form.parts.field.tag")]
    [InlineData("\"form\": { \"parts\": { \"field\": { \"tag\": \"div onclick=x\" } } }", "form.parts.field.tag")]
    [InlineData("\"form\": { \"parts\": { \"input\": { \"attributes\": { \"onfocus\": \"x()\" } } } }", "attributes.onfocus")]
    [InlineData("\"form\": { \"parts\": { \"input\": { \"attributes\": { \"style\": \"x\" } } } }", "attributes.style")]
    [InlineData("\"form\": { \"parts\": { \"input\": { \"attributes\": { \"id\": \"x\" } } } }", "attributes.id")]
    [InlineData("\"form\": { \"parts\": { \"input\": { \"attributes\": { \"name\": \"x\" } } } }", "attributes.name")]
    [InlineData("\"form\": { \"parts\": { \"form\": { \"attributes\": { \"action\": \"/x\" } } } }", "attributes.action")]
    [InlineData("\"form\": { \"parts\": { \"input\": { \"attributes\": { \"data-wl-action\": \"/x\" } } } }", "attributes.data-wl-action")]
    [InlineData("\"form\": { \"parts\": { \"input\": { \"attributes\": { \"DATA-WL-SAVE\": \"/x\" } } } }", "attributes.DATA-WL-SAVE")]
    [InlineData("\"form\": { \"parts\": { \"input\": { \"attributes\": { \"data-x\\\" onclick\": \"1\" } } } }", "attributes.data-x")]
    [InlineData("\"form\": { \"parts\": { \"input\": { \"attributes\": { \"data-x\": \"<img src=x>\" } } } }", "attributes.data-x")]
    [InlineData("\"form\": { \"parts\": { \"input\": { \"attributes\": { \"data-x\": \"javascript:alert(1)\" } } } }", "attributes.data-x")]
    [InlineData("\"form\": { \"parts\": { \"input\": { \"attributes\": { \"data-x\": \"https://evil.example/\" } } } }", "attributes.data-x")]
    [InlineData("\"form\": { \"parts\": { \"input\": { \"attributes\": { \"data-x\": \"//evil.example/\" } } } }", "attributes.data-x")]
    [InlineData("\"form\": { \"parts\": { \"summary\": { \"attributes\": { \"role\": \"dialog\" } } } }", "attributes.role")]
    [InlineData("\"form\": { \"requiredMarker\": \"<b>*</b>\" }", "form.requiredMarker")]
    [InlineData("\"form\": { \"valueVariable\": \"color:red;--x\" }", "form.valueVariable")]
    [InlineData("\"form\": { \"types\": { \"range\": { \"parts\": { \"error\": \"x\" } } } }", "form.types.range.parts.error")]
    [InlineData("\"form\": { \"types\": { \"hidden\": { } } }", "form.types.hidden")]
    [InlineData("\"layout\": { \"widget\": \"a\\nb\" }", "layout.widget")]
    [InlineData("\"assets\": { \"styles\": [\"https://cdn.example/x.css\"] }", "assets.styles[0]")]
    [InlineData("\"assets\": { \"styles\": [\"//cdn.example/x.css\"] }", "assets.styles[0]")]
    [InlineData("\"assets\": { \"styles\": [\"/x.css\"] }", "assets.styles[0]")]
    [InlineData("\"assets\": { \"styles\": [\"../x.css\"] }", "assets.styles[0]")]
    [InlineData("\"assets\": { \"styles\": [\"a/.env/x.css\"] }", "assets.styles[0]")]
    [InlineData("\"assets\": { \"styles\": [\"x.js\"] }", "assets.styles[0]")]
    [InlineData("\"assets\": { \"scripts\": [{ \"path\": \"x.js\" }] }", "assets.scripts[0].type")]
    [InlineData("\"assets\": { \"scripts\": [{ \"path\": \"javascript:x.js\", \"type\": \"module\" }, { \"path\": \"data:text/x.js\", \"type\": \"inline\" }] }", "assets.scripts[1].type")]
    public void Refuses_hostile_values(string body, string path) => Assert.Contains(path, Problems(Kit(body)));

    [Theory]
    [InlineData("{ \"tag\": \"iframe\", \"slot\": \"message\" }", "'iframe' is not an allowed element")]
    [InlineData("{ \"tag\": \"a\", \"slot\": \"message\" }", "'a' is not an allowed element")]
    [InlineData("{ \"tag\": \"form\", \"slot\": \"message\" }", "'form' is not an allowed element")]
    [InlineData("{ \"tag\": \"dialog\", \"slot\": \"message\" }", "only for the root of ui.confirm")]
    [InlineData("{ \"class\": \"x\" }", "needs an element with \"slot\": \"message\"")]
    [InlineData("{ \"children\": [{ \"slot\": \"message\" }, { \"slot\": \"message\" }] }", "'message' is used twice")]
    [InlineData("{ \"children\": [{ \"slot\": \"message\" }, { \"slot\": \"confirm\", \"tag\": \"button\" }] }", "not 'confirm'")]
    [InlineData("{ \"children\": [{ \"slot\": \"message\" }, { \"slot\": \"close\" }] }", "must be button for the slot 'close'")]
    [InlineData("{ \"children\": [{ \"slot\": \"message\" }, { \"tag\": \"button\" }] }", "button needs the slot")]
    [InlineData("{ \"slot\": \"message\", \"text\": \"x\" }", "is filled with text")]
    [InlineData("{ \"slot\": \"message\", \"onclick\": \"x\" }", "onclick: is not a known field")]
    [InlineData("{ \"slot\": \"message\", \"innerHTML\": \"<b>\" }", "innerHTML: is not a known field")]
    [InlineData("{ \"slot\": \"message\", \"variant\": \"yes\" }", "variant: must be true or false")]
    public void Refuses_hostile_trees(string root, string message) =>
        Assert.Contains(message, Problems(Kit($"\"ui\": {{ \"toast\": {{ \"root\": {root} }} }}")));

    [Fact]
    public void Limits_the_size_of_files_and_trees()
    {
        var deep = "{ \"slot\": \"message\" }";
        for (var i = 0; i < 12; i++)
            deep = $"{{ \"children\": [{deep}] }}";
        Assert.Contains("is too large", Problems(Kit($"\"ui\": {{ \"toast\": {{ \"root\": {deep} }} }}")));
        var wide = string.Join(",", Enumerable.Repeat("{ \"class\": \"x\" }", 40));
        Assert.Contains("is too large", Problems(Kit($"\"ui\": {{ \"toast\": {{ \"root\": {{ \"children\": [{{ \"slot\": \"message\" }}, {{ \"children\": [{wide}] }}] }} }} }}")));
        Assert.Contains("larger than 256 KB", Problems(Kit($"\"description\": \"{new string('x', 300_000)}\"")));
        Assert.Contains("longer than 2048", Problems(Kit($"\"layout\": {{ \"widget\": \"{new string('x', 2100)}\" }}")));
    }

    [Fact]
    public void A_confirm_dialog_is_a_dialog_with_both_buttons()
    {
        var problems = Problems(Kit("\"ui\": { \"confirm\": { \"root\": { \"children\": [{ \"slot\": \"message\" }] } } }"));
        Assert.Contains("ui.confirm.root.tag: must be dialog", problems);
        Assert.Contains("\"slot\": \"confirm\"", problems);
        Assert.Contains("\"slot\": \"cancel\"", problems);
    }

    [Fact]
    public void A_missing_file_is_named()
    {
        var error = Assert.Throws<WebUiKitException>(() => new WebUiKitRegistry([WebUiKitSource.File("nope.uikit.json")], [], FormTestServices.Config()));
        Assert.Contains("nope.uikit.json", error.Message);
        Assert.Contains("does not exist", error.Message);
    }

    [Fact]
    public void Utility_class_syntax_is_accepted()
    {
        var kit = Registry(Kit("""
            "form": { "parts": { "input": "w-1/2 md:hover:bg-blue-500/50 !mt-[3px] sm:stepper-horizontal bg-[color:var(--x)] is-6-desktop [&>*]:mt-1 after:content-['*'] before:content-[\"→\"] data-[state=open]:p-1 [&:nth-child(3)]:py-2 {x};`?@y" } }
            """)).Find("test")!;
        Assert.StartsWith("w-1/2 md:hover", kit.Part(WebUiKitPart.Input)!.Class);
        Assert.Contains("[&>*]:mt-1 after:content-['*'] before:content-[\"→\"]", kit.Part(WebUiKitPart.Input)!.Class);
    }

    [Theory]
    [InlineData(" a")]
    [InlineData("a ")]
    [InlineData("a  b")]
    [InlineData("a\tb")]
    [InlineData("a\u00a0b")] // the browser would split here
    [InlineData("a\ufeffb")]
    [InlineData("a\u202eb")]
    [InlineData("a<b")]
    public void Class_lists_split_the_same_way_on_both_sides(string value) => Assert.NotNull(WebUiKitRules.CheckClass(value));

    [Theory]
    [InlineData("toast")]
    [InlineData("overlay")]
    [InlineData("confirm")]
    public void A_tree_cannot_be_null(string tree)
    {
        Assert.Contains($"ui.{tree}.root: cannot be null", Problems(Kit($"\"ui\": {{ \"{tree}\": {{ \"root\": null }} }}")));
        Registry(Kit($"\"extends\": \"plain\", \"ui\": {{ \"{tree}\": {{ \"closeDelay\": 5 }} }}"));
    }
}
