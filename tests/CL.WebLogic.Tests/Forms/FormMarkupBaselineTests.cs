using System.Text.RegularExpressions;
using CL.WebLogic.Forms.Models;
using CL.WebLogic.Forms.Rendering;
using CL.WebLogic.Forms.Services;
using Microsoft.AspNetCore.Http;

namespace CL.WebLogic.Tests.Forms;

/// <summary>
/// The markup forms had before UI kits (captured from 5.1.32): every field type, values, errors, wizard steps and
/// repeaters, for both looks the library had built in. The kits must still produce it.
/// <c>WEBLOGIC_UPDATE_GOLDEN=1</c> accepts new markup; do that only for a difference the upgrade guide explains.
/// </summary>
public sealed partial class FormMarkupBaselineTests
{
    private static readonly string[] Scenarios = ["empty", "values", "errors", "options", "wizard-1", "wizard-2", "wizard-3"];

    public static TheoryData<string, string> Cases()
    {
        var data = new TheoryData<string, string>();
        foreach (var kit in new[] { "bootstrap5", "plain" })
        foreach (var scenario in Scenarios)
            data.Add(kit, scenario);
        return data;
    }

    [Theory, MemberData(nameof(Cases))]
    public async Task Matches_the_markup_before_ui_kits(string kit, string scenario)
    {
        var actual = Normalize(await RenderAsync(kit, scenario));
        var path = RepoFiles.Path($"tests/CL.WebLogic.Tests/Forms/Baseline/{kit}/{scenario}.html");
        if (Environment.GetEnvironmentVariable("WEBLOGIC_UPDATE_GOLDEN") == "1")
        {
            Directory.CreateDirectory(Path.GetDirectoryName(path)!);
            await File.WriteAllTextAsync(path, actual);
        }
        Assert.Equal((await File.ReadAllTextAsync(path)).Replace("\r\n", "\n", StringComparison.Ordinal), actual);
    }

    private static ValueTask<string> RenderAsync(string kit, string scenario)
    {
        var http = new DefaultHttpContext();
        http.Request.Path = "/page";
        var wizard = scenario.StartsWith("wizard", StringComparison.Ordinal);
        return new WebFormRenderer(FormTestServices.RendererServices(kit: kit)).RenderAsync(new WebFormRenderRequest
        {
            Definition = WebFormDefinitionBuilder.Build(wizard ? typeof(ThreeStepForm) : typeof(AllTypesForm)),
            HttpContext = http,
            Values = scenario is "values" or "errors" ? Values() : FormTestServices.Values(),
            Errors = scenario == "errors" ? Errors() : null,
            StepIndex = wizard ? scenario[^1] - '1' : 0,
            WizardToken = scenario == "wizard-2" ? "wizard-token" : null,
            CssClass = scenario == "options" ? "extra" : null,
            SubmitLabel = scenario == "options" ? "Go" : null,
            Action = scenario == "options" ? "/elsewhere" : null
        }, CancellationToken.None);
    }

    private static Dictionary<string, Microsoft.Extensions.Primitives.StringValues> Values() => FormTestServices.Values(
        ("Text", "Ann \"A\" <b>"), ("TextArea", "Line 1\nLine 2"), ("Email", "a@b.co"), ("Password", "secret99"), ("Number", "3.5"), ("Range", "40"),
        ("Date", "2026-01-02"), ("Time", "10:30"), ("DateTimeLocal", "2026-01-02T10:30"), ("Color", "#ff0000"), ("Tel", "+45 12345678"),
        ("Url", "https://example.com/"), ("Hidden", "h1"), ("Checkbox", "true"), ("CheckboxList", "green"), ("Radio", "l"), ("Select", "a"),
        ("MultiSelect", "x"), ("MultiSelect", "y"), ("Autocomplete", "Aarhus"), ("RichText", "<p>Hi</p>"), ("Locked", "fixed"), ("OnlyForAlpha", "yes"),
        ("Repeater[0].Name", "First"), ("Repeater[0].Active", "true"), ("Repeater[2].Name", "Third"), ("Repeater[2].Kind", "2"));

    private static WebFormErrors Errors()
    {
        var errors = new WebFormErrors();
        errors.Add("", "Could not save.");
        foreach (var field in WebFormDefinitionBuilder.Build(typeof(AllTypesForm)).Fields.Where(f => f.Type != WebFieldType.Hidden))
            errors.Add(field.Name, field.Name + " is wrong.");
        errors.Add("Repeater[0].Name", "Name is wrong.");
        errors.Add("Repeater[2].Active", "Active is wrong.");
        return errors;
    }

    private static string Normalize(string html) =>
        Timestamp().Replace(html, "$1TIMESTAMP").Replace("\r\n", "\n", StringComparison.Ordinal);

    [GeneratedRegex("(name=\"__wl_ts\" value=\")[^\"]*")]
    private static partial Regex Timestamp();
}
