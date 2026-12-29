using System.Text.Json;
using System.Text.RegularExpressions;
using CL.WebLogic.Templates.Parsing;
using CL.WebLogic.Templates.Rendering;
using CL.WebLogic.Testing.Services;
using CL.WebLogic.Tests.Forms;

namespace CL.WebLogic.Tests.Templates;

/// <summary>
/// Runs every example of the partials and common-mistakes parts of <c>docs/guides/templates.md</c>. The
/// <c>&lt;!-- example: … --&gt;</c> comment above a code block or table says what it is.
/// </summary>
public sealed partial class TemplateGuideTests
{
    public static TheoryData<string> Engines => ["closure", "interpreter"];

    [GeneratedRegex(@"<!-- example: (?<kind>\S+) -->\n(?:```\w+\n(?<code>.*?)\n```|(?<table>(?:\|[^\n]*\n)+))", RegexOptions.Singleline)]
    private static partial Regex Example();

    [GeneratedRegex(@"^\| `(?<first>.*?)` \| (?:`(?<second>.*?)` )?", RegexOptions.Multiline)]
    private static partial Regex Row();

    private static string Part()
    {
        var guide = File.ReadAllText(RepoFiles.Path("docs/guides/templates.md")).ReplaceLineEndings("\n");
        var start = guide.IndexOf("\n## Partials\n", StringComparison.Ordinal);
        var end = guide.IndexOf("\n## Encoding contexts\n", StringComparison.Ordinal);
        Assert.True(start >= 0 && end > start);
        return guide[start..end];
    }

    private static object? FromJson(JsonElement element) => element.ValueKind switch
    {
        JsonValueKind.Object => element.EnumerateObject().ToDictionary(p => p.Name, p => FromJson(p.Value), StringComparer.OrdinalIgnoreCase),
        JsonValueKind.Array => element.EnumerateArray().Select(FromJson).ToList(),
        JsonValueKind.String => element.GetString(),
        JsonValueKind.Number => element.GetInt32(),
        JsonValueKind.True => true,
        JsonValueKind.False => false,
        _ => null
    };

    [Theory, MemberData(nameof(Engines))]
    public async Task EveryExampleDoesWhatTheGuideSays(string engine)
    {
        var part = Part();
        var examples = Example().Matches(part);
        // Every code block is an example, so none can go unchecked.
        Assert.Equal(part.Split('\n').Count(l => l.StartsWith("```", StringComparison.Ordinal)) / 2, examples.Count(m => m.Groups["code"].Success));

        var renderer = new TemplateTestRenderer(engine == "closure" ? new ClosureTemplateCompiler() : new TemplateInterpreter());
        object? model = null;
        string page = "", broken = "";
        var outputs = 0;
        foreach (Match example in examples)
        {
            var kind = example.Groups["kind"].Value;
            var code = example.Groups["code"].Value;
            var rows = Row().Matches(example.Groups["table"].Value)
                .Select(r => (First: r.Groups["first"].Value.Replace("\\|", "|"), Second: r.Groups["second"].Value.Replace("\\|", "|")))
                .ToList();
            switch (kind)
            {
                case "model": model = FromJson(JsonElement.Parse(code)); break;
                case "page": page = code; break;
                case "output":
                    Assert.Equal(code, await renderer.RenderSourceAsync(page, model));
                    outputs++;
                    break;
                case "broken": broken = code; break;
                case "message":
                    Assert.Equal(code, Assert.Throws<TemplateParseException>(() => TemplateParser.Parse(broken, "templates/rooms.html")).Message);
                    break;
                case "refused":
                    Assert.NotEmpty(rows);
                    foreach (var (wrong, right) in rows)
                    {
                        Assert.Throws<TemplateParseException>(() => TemplateParser.Parse(wrong));
                        TemplateParser.Parse(right);
                    }
                    break;
                case "literal":
                    Assert.NotEmpty(rows);
                    foreach (var (text, _) in rows)
                        Assert.Equal(text, await renderer.RenderSourceAsync(text, model));
                    break;
                default:
                    Assert.StartsWith("partials/", kind);
                    renderer.Templates.Add(kind, code);
                    break;
            }
        }
        Assert.True(outputs >= 7);
    }
}
