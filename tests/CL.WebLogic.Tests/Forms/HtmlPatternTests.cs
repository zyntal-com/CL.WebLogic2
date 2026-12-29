using System.ComponentModel.DataAnnotations;
using System.Text.Json;
using System.Text.RegularExpressions;
using CL.WebLogic.Forms.Attributes;
using CL.WebLogic.Forms.Models;
using CL.WebLogic.Forms.Rendering;
using CL.WebLogic.Forms.Services;
using Microsoft.AspNetCore.Http;

namespace CL.WebLogic.Tests.Forms;

/// <summary>The HTML <c>pattern</c> attribute of a .NET regular expression (<c>tests/client/html-patterns.json</c>).</summary>
public sealed class HtmlPatternTests
{
    private sealed record Case(string Net, string? Html, string[]? Yes, string[]? No);

    private static Case[] Cases() => JsonSerializer.Deserialize<Case[]>(
        File.ReadAllText(Path.Combine(AppContext.BaseDirectory, "html-patterns.json")), JsonSerializerOptions.Web)!;

    [Fact]
    public void Converts_or_leaves_out()
    {
        foreach (var c in Cases())
        {
            Assert.True(c.Html == WebHtmlPattern.Convert(c.Net), $"{c.Net} gave {WebHtmlPattern.Convert(c.Net)}");
            // The values are what .NET itself says, so the browser test compares like with like.
            var regex = new Regex("^(?:" + c.Net + ")$", RegexOptions.CultureInvariant, TimeSpan.FromSeconds(1));
            Assert.All(c.Yes ?? [], v => Assert.True(regex.IsMatch(v), $"{c.Net} refuses {v}"));
            Assert.All(c.No ?? [], v => Assert.False(regex.IsMatch(v), $"{c.Net} accepts {v}"));
        }
    }

    [WebForm(Id = "slug")]
    private sealed class SlugForm
    {
        [RegularExpression("[a-z0-9][a-z0-9-]*")]
        public string Slug { get; set; } = "";

        [RegularExpression(@"\Aabc")]
        public string Code { get; set; } = "";
    }

    [Fact]
    public async Task The_attribute_is_converted_and_the_client_script_keeps_the_expression()
    {
        var renderer = new WebFormRenderer(FormTestServices.RendererServices(kit: "plain"));
        var html = await renderer.RenderAsync(new WebFormRenderRequest
        {
            Definition = WebFormDefinitionBuilder.Build(typeof(SlugForm)),
            HttpContext = new DefaultHttpContext(),
            Values = FormTestServices.Values()
        }, CancellationToken.None);

        Assert.Contains("pattern=\"[a-z0-9][a-z0-9\\-]*\"", html);
        Assert.Single(Regex.Matches(html, " pattern=\""));
        var schema = JsonElement.Parse(Regex.Match(html, "data-wl-form-schema>(.*?)</script>").Groups[1].Value);
        var patterns = schema.GetProperty("fields").EnumerateArray().Select(f => f.GetProperty("pattern").GetString()!).ToArray();
        Assert.Equal(["[a-z0-9][a-z0-9-]*", @"\Aabc"], patterns);
    }
}
