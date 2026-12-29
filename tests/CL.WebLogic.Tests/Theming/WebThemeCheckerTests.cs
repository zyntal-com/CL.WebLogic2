using CL.WebLogic.Theming.Services;

namespace CL.WebLogic.Tests.Theming;

public sealed class WebThemeCheckerTests : IDisposable
{
    private readonly string _theme = Directory.CreateTempSubdirectory("wl-themecheck-").FullName;

    [Fact]
    public void Reports_each_broken_template_with_its_position_and_skips_assets()
    {
        Write("templates/ok.html", "<p>{model:name}</p>");
        Write("templates/handler.html", "<p>fine</p>\n<button onclick=\"go({model:id})\">Go</button>");
        Write("partials/script.html", "<script>var user = {model:name};</script>");
        Write("layouts/broken.html", "{if:model:x}<p>never closed</p>");
        Write("assets/docs/readme.html", "<a onclick=\"x()\">not a template</a>");
        Write(".git/hooks/sample.html", "{if:");

        var issues = WebThemeChecker.Check(_theme);

        Assert.Equal(["layouts/broken.html", "partials/script.html", "templates/handler.html"], issues.Select(i => i.File));
        var handler = issues.Single(i => i.File == "templates/handler.html");
        Assert.Equal(2, handler.Line);
        Assert.True(handler.Column > 1);
        Assert.StartsWith("templates/handler.html(2,", handler.ToString());
        Assert.DoesNotContain("templates/handler.html(2,", handler.Message); // the position is not repeated
    }

    [Theory]
    [InlineData("samples/StarterWebsite/theme")]
    [InlineData("samples/MiniBlog/theme")]
    [InlineData("samples/Showcase/themes/showcase")]
    [InlineData("samples/Showcase/themes/weblogic-ui")]
    public void The_sample_themes_parse(string theme)
    {
        // Walk up to the repository root (absent when the tests run from a package-only checkout).
        for (var dir = new DirectoryInfo(AppContext.BaseDirectory); dir is not null; dir = dir.Parent)
        {
            if (File.Exists(Path.Combine(dir.FullName, "CL.WebLogic2.slnx")))
            {
                Assert.Empty(WebThemeChecker.Check(Path.Combine(dir.FullName, theme)));
                return;
            }
        }
    }

    [Fact]
    public void Reports_layouts_and_partials_that_do_not_exist()
    {
        Write("templates/page.html", "{layout:layouts/nope}<p>hi</p>");
        Write("templates/list.html",
            "<ul>\n{foreach:model:items}{if:item:x}{partial:partials/gone}{/if}{/foreach}\n</ul>{section:head}{partial:local}{/section}");
        Write("templates/ok.html", "{layout:layouts/main}{partial:sibling}{partial:/partials/nav}{partial:partials/{model:kind}}");
        Write("templates/sibling.html", "<p></p>");
        Write("layouts/main.html", "{renderbody}");
        Write("partials/nav.html", "<nav></nav>");

        var issues = WebThemeChecker.Check(_theme);

        Assert.Equal(["templates/list.html", "templates/list.html", "templates/page.html"], issues.Select(i => i.File));
        var gone = Assert.Single(issues, i => i.Message.Contains("'partials/gone.html'"));
        Assert.Equal(2, gone.Line);
        Assert.Contains(issues, i => i.Message.Contains("'templates/local.html'"));
        Assert.Contains(issues, i => i.Message.Contains("{layout:layouts/nope}"));
    }

    [Fact]
    public void Layouts_and_partials_of_parent_themes_and_plugin_folders_are_found()
    {
        Write("base/theme.json", "{}");
        Write("base/layouts/main.html", "{renderbody}");
        Write("base/templates/page.html", "<main>{block:body}{partial:partials/from-child}{/block}</main>");
        Write("child/theme.json", "{ \"parent\": \"base\" }");
        Write("child/partials/from-child.html", "<p></p>");
        Write("child/templates/page.html", "{extends:parent}{block:body}{parent}{partial:partials/from-plugin}{/block}");
        Write("child/templates/home.html", "{layout:layouts/main}<p></p>");
        Write("plugin/partials/from-plugin.html", "<p></p>");
        var child = Path.Combine(_theme, "child");

        Assert.Contains("'partials/from-plugin.html'", Assert.Single(WebThemeChecker.Check(child)).Message);
        Assert.Empty(WebThemeChecker.Check(child, "assets", [Path.Combine(_theme, "plugin")]));
    }

    [Fact]
    public void Linked_folders_are_not_followed() // security audit INFO-04
    {
        var outside = Directory.CreateTempSubdirectory("wl-themecheck-out-").FullName;
        try
        {
            File.WriteAllText(Path.Combine(outside, "broken.html"), "{if:");
            try
            {
                Directory.CreateSymbolicLink(Path.Combine(_theme, "linked"), outside);
            }
            catch (Exception ex) when (ex is UnauthorizedAccessException or IOException)
            {
                return; // Windows without the symlink privilege; Linux CI runs the rest.
            }
            Assert.Empty(WebThemeChecker.Check(_theme));
        }
        finally
        {
            Directory.Delete(outside, recursive: true);
        }
    }

    [Fact]
    public void A_missing_folder_is_an_error() =>
        Assert.Throws<DirectoryNotFoundException>(() => WebThemeChecker.Check(Path.Combine(_theme, "nope")));

    public void Dispose() => Directory.Delete(_theme, recursive: true);

    private void Write(string path, string content)
    {
        var full = Path.Combine(_theme, path);
        Directory.CreateDirectory(Path.GetDirectoryName(full)!);
        File.WriteAllText(full, content);
    }
}
