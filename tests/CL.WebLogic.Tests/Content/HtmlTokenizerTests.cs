using CL.WebLogic.Content.Models;
using CL.WebLogic.Content.Services;

namespace CL.WebLogic.Tests.Content;

public sealed class HtmlTokenizerTests
{
    private static string Shape(string html) => string.Join(" | ", HtmlTokenizer.Tokenize(html).Select(t => t.Kind switch
    {
        HtmlTokenKind.Text => "text:" + t.Text,
        HtmlTokenKind.Comment => "comment:" + t.Text,
        HtmlTokenKind.StartTag => "<" + t.Name + (t.SelfClosing ? "/" : "") + ">",
        HtmlTokenKind.EndTag => "</" + t.Name + ">",
        _ => t.Kind.ToString()
    }));

    [Theory] // security audit INFO-03: comments end where a browser ends them
    [InlineData("<!--><b>x</b>-->", "comment: | <b> | text:x | </b> | text:-->")]
    [InlineData("<!---><b>x</b>", "comment: | <b> | text:x | </b>")]
    [InlineData("<!-- a --!><b>x</b>", "comment: a  | <b> | text:x | </b>")]
    [InlineData("<!-- a --><b>x</b>", "comment: a  | <b> | text:x | </b>")]
    public void Comments_end_like_in_a_browser(string html, string expected) => Assert.Equal(expected, Shape(html));

    [Fact]
    public void A_self_closed_script_still_opens_its_raw_text() // security audit INFO-03
    {
        Assert.Equal("<script> | text:<b>x</b> | </script>", Shape("<script/><b>x</b></script>"));
        Assert.Equal("<br/>", Shape("<br/>"));
    }
}
