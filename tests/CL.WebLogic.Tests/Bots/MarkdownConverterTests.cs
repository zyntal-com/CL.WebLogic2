using CL.WebLogic.Seo.Services;

namespace CL.WebLogic.Tests.Bots;

public sealed class MarkdownConverterTests
{
    [Fact]
    public void The_main_content_becomes_markdown()
    {
        const string html = """
            <html><head><title>Ignored &amp; title</title><style>p{}</style></head><body>
            <header><nav><a href="/">Home</a></nav></header>
            <main>
              <h1>Hello &amp; welcome</h1>
              <p>Some <strong>bold</strong>, <em>soft</em> and <code>code</code> with a <a href="/about">link</a>.</p>
              <ul><li>One</li><li>Two<ol><li>Nested</li></ol></li></ul>
              <pre><code>var x = 1;
            var y = 2;</code></pre>
              <blockquote><p>Quoted</p></blockquote>
              <table><tr><th>Name</th><th>Size</th></tr><tr><td>A</td><td>1</td></tr></table>
              <img src="/a.png" alt="Pic">
              <div hidden>secret</div><p data-llm-skip>skip me</p><form><input name="q"></form>
              <script>alert(1)</script>
            </main>
            <footer>Footer</footer></body></html>
            """;

        var markdown = WebMarkdownConverter.Convert(html);

        Assert.Equal("""
            # Hello & welcome

            Some **bold**, _soft_ and `code` with a [link](/about).

            - One
            - Two
              1. Nested

            ```
            var x = 1;
            var y = 2;
            ```

            > Quoted

            | Name | Size |
            | --- | --- |
            | A | 1 |

            ![Pic](/a.png)

            """.Replace("\r\n", "\n", StringComparison.Ordinal), markdown);
    }

    [Fact]
    public void Links_and_images_cannot_break_out_of_their_markdown() // security audit LOW-12
    {
        var markdown = WebMarkdownConverter.Convert(
            "<body><a href=\"/a) [x](javascript:alert(1)\">go</a> <a href=\" JAVASCRIPT:alert(1)\">js</a> <a href=\"/b\">a ] b\nc</a>"
            + " <img src=\"vbscript:x\" alt=\"v\"><img src=\"/i.png\" alt=\"x](javascript:y)\"></body>");
        Assert.Contains("[go](/a%29%20[x]%28javascript:alert%281%29)", markdown, StringComparison.Ordinal);
        Assert.DoesNotContain("JAVASCRIPT", markdown, StringComparison.Ordinal); // the link is dropped, its text stays
        Assert.Contains("[a \\] b c](/b)", markdown, StringComparison.Ordinal);
        Assert.DoesNotContain("vbscript", markdown, StringComparison.Ordinal);
        Assert.Contains("![x\\](javascript:y)](/i.png)", markdown, StringComparison.Ordinal);
    }

    [Fact]
    public void Page_text_cannot_become_live_markdown_or_html() // L22
    {
        var markdown = WebMarkdownConverter.Convert(
            "<body><p>[x](javascript:alert(1)) &lt;img src=x onerror=alert(1)&gt; *bold* _em_ `tick` \\ # ! </p>"
            + "<p>- not a list</p><p>1. not numbered</p><p>+ plus</p><p># not a heading</p>"
            + "<p><code>a`b</code></p><pre>```\n[x](javascript:y)\n```</pre></body>");

        Assert.Contains("\\[x\\](javascript:alert(1))", markdown, StringComparison.Ordinal);
        Assert.Contains("\\<img src=x onerror=alert(1)\\>", markdown, StringComparison.Ordinal);
        Assert.Contains("\\*bold\\* \\_em\\_ \\`tick\\` \\\\ # !", markdown, StringComparison.Ordinal);
        Assert.Contains("\n\\- not a list\n", markdown, StringComparison.Ordinal);
        Assert.Contains("\n1\\. not numbered\n", markdown, StringComparison.Ordinal);
        Assert.Contains("\n\\+ plus\n", markdown, StringComparison.Ordinal);
        Assert.Contains("\n\\# not a heading\n", markdown, StringComparison.Ordinal);
        Assert.Contains("``a`b``", markdown, StringComparison.Ordinal); // a backtick cannot end the code span
        Assert.Contains("````\n```\n[x](javascript:y)\n```\n````", markdown, StringComparison.Ordinal); // nor the code block
    }

    [Fact]
    public void A_title_is_escaped_too()
    {
        Assert.Equal("# \\<b\\> \\[x\\]\n\nText\n", WebMarkdownConverter.Convert("<title>&lt;b&gt; [x]</title><body><p>Text</p></body>"));
    }

    [Fact]
    public void The_title_is_used_when_there_is_no_heading_and_scripts_never_leak()
    {
        var markdown = WebMarkdownConverter.Convert("<title>About us</title><body><p>Text</p><script>var secret = 1;</script><a href=\"javascript:alert(1)\">x</a></body>");
        Assert.Equal("# About us\n\nText\n\nx\n", markdown);
    }
}
