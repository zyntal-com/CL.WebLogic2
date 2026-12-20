using CL.WebLogic.Content.Services;

namespace CL.WebLogic.Tests.Content;

/// <summary>Dropped elements must not swallow the rest of the document (security review L20).</summary>
public sealed class WebHtmlSanitizerDropTests
{
    private static readonly WebHtmlSanitizer Sanitizer = new();

    [Theory]
    [InlineData("<p>Hello <embed src=x> world</p><p>after</p>", "<p>Hello  world</p><p>after</p>")]
    [InlineData("<p>a<frame src=x>b</p><p>after</p>", "<p>ab</p><p>after</p>")]
    [InlineData("<p>a<option>b</p><p>after</p>", "<p>ab</p><p>after</p>")]
    [InlineData("<p>a<option>b<option>c</p><p>after</p>", "<p>abc</p><p>after</p>")]
    [InlineData("<p>a<object data=x>b</p><p>after</p>", "<p>a</p><p>after</p>")]
    [InlineData("<p>a<select><option>b</option></select>c</p>", "<p>ac</p>")]
    [InlineData("<p>a<object><object>b</object>c</object>d</p>", "<p>ad</p>")]
    public void DroppedElementsEndWhereTheBrowserEndsThem(string input, string expected) =>
        Assert.Equal(expected, Sanitizer.Sanitize(input).Html);
}
