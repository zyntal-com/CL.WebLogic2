using System.Security.Cryptography;
using System.Text;
using CL.WebLogic.IntegrationTests.Security;
using CL.WebLogic.Performance.Services;
using CL.WebLogic.Results;
using CL.WebLogic.Routing.Services;
using CL.WebLogic.Security.Antiforgery;
using CL.WebLogic.Testing.Services;
using Microsoft.Extensions.DependencyInjection;

namespace CL.WebLogic.IntegrationTests.Caching;

public sealed class StaticExportTests : IDisposable
{
    private readonly string _output = Path.Combine(Path.GetTempPath(), "wl-export-" + Guid.NewGuid().ToString("N"));

    public void Dispose()
    {
        if (Directory.Exists(_output))
            Directory.Delete(_output, recursive: true);
    }

    private static async Task<WebLogicTestHost> StartAsync()
    {
        var host = await SecurityTestSite.StartAsync(config =>
        {
            config.Theme.LocalPath = "themes/main";
            config.Theme.Settings["accent"] = "#00ff00";
        }, web => web.AddContributor(new DelegateContributor(b =>
        {
            b.MapPage("/", (_, _) => ValueTask.FromResult<WebResult>(WebResult.Page("templates/home"))).AllowAnonymous();
            b.MapPage("/about", (_, _) => ValueTask.FromResult<WebResult>(WebResult.Page("templates/home"))).AllowAnonymous();
            b.MapPage("/odd", (_, _) => ValueTask.FromResult<WebResult>(WebResult.Page("templates/odd"))).AllowAnonymous();
            b.MapPage("/contact", (r, _) =>
            {
                r.GetRequiredService<IWebCsrfTokens>().GetToken(r.HttpContext);
                return ValueTask.FromResult<WebResult>(WebResult.Page("templates/home"));
            }).AllowAnonymous();
        }), new Routing.Models.WebContributorDescriptor { Id = "tests.export", Name = "Export" }));
        host.WriteContentFile("themes/main/theme.json", """{ "settings": { "accent": { "type": "color", "default": "#000000" } } }""");
        host.WriteContentFile("themes/main/layouts/site.html",
            "<html><head>{theme_css}<link rel=\"stylesheet\" href=\"{asset:site.css}\"><script>var started = 1;</script></head><body>{renderbody}</body></html>");
        host.WriteContentFile("themes/main/templates/home.html", "{layout:layouts/site}<h1>home</h1><img src=\"{asset:logo.svg}\">");
        host.WriteContentFile("themes/main/templates/odd.html",
            "{layout:layouts/site}<img src=\"/a/%2e%2e/%2e%2e/%2e%2e/x.png\"><img src=\"/a/%5c..%5c..%5cy.png\"><img src=\"/b%3Az.png\">");
        host.WriteContentFile("themes/main/assets/site.css", "@font-face { src: url(fonts/body.woff2); } body { color: var(--theme-accent); }");
        host.WriteContentFile("themes/main/assets/fonts/body.woff2", "font");
        host.WriteContentFile("themes/main/assets/logo.svg", "<svg xmlns=\"http://www.w3.org/2000/svg\"/>");
        return host;
    }

    private static string Hash(string text) => "'sha256-" + Convert.ToBase64String(SHA256.HashData(Encoding.UTF8.GetBytes(text))) + "'";

    [Fact]
    public async Task Public_pages_are_exported_with_hash_policies_and_their_files()
    {
        await using var host = await StartAsync();
        var result = await WebStaticExporter.ExportAsync(host.CreateClient(), ["/", "/about", "/contact", "/../secret", "/missing"], _output, CancellationToken.None);

        Assert.Equal(["/", "/about"], result.Pages);
        Assert.Contains("personal", result.Skipped["/contact"], StringComparison.Ordinal); // CSRF token cookie
        Assert.Equal("not a site path", result.Skipped["/../secret"]);
        Assert.Equal("not HTML", result.Skipped["/missing"]); // the test site's fallback route answers 200 text

        var index = await File.ReadAllTextAsync(Path.Combine(_output, "index.html"));
        Assert.DoesNotContain("nonce=", index);
        Assert.Contains("<script>var started = 1;</script>", index);
        Assert.True(File.Exists(Path.Combine(_output, "about", "index.html")));
        Assert.Equal("font", await File.ReadAllTextAsync(Path.Combine(_output, "assets", "fonts", "body.woff2")));
        Assert.True(File.Exists(Path.Combine(_output, "assets", "site.css")));
        Assert.True(File.Exists(Path.Combine(_output, "assets", "logo.svg")));
        Assert.True(File.Exists(Path.Combine(_output, "_weblogic", "speculation-rules.json")));

        var headers = await File.ReadAllTextAsync(Path.Combine(_output, "_headers"));
        var csp = headers.Split('\n').First(l => l.StartsWith("  Content-Security-Policy: ", StringComparison.Ordinal))["  Content-Security-Policy: ".Length..];
        Assert.DoesNotContain("'nonce-", csp);
        Assert.DoesNotContain("'strict-dynamic'", csp);
        Assert.Contains("script-src 'self' " + Hash("var started = 1;"), csp);
        Assert.Contains("style-src 'self' " + Hash(":root{--theme-accent:#00ff00;}"), csp);
        Assert.Contains("\n/about\n", "\n" + headers);
        Assert.Contains("X-Frame-Options: DENY", headers);
        Assert.True(File.Exists(Path.Combine(_output, "headers.json")));
    }

    [Fact]
    public async Task Encoded_traversal_in_page_urls_is_skipped_not_fatal() // L39
    {
        await using var host = await StartAsync();
        var result = await WebStaticExporter.ExportAsync(host.CreateClient(), ["/odd", "/%2e%2e/secret"], _output, CancellationToken.None);

        Assert.Equal(["/odd"], result.Pages);
        Assert.Equal("not a site path", result.Skipped["/%2e%2e/secret"]);
        Assert.Equal("not a site path", result.Skipped["/a/%2e%2e/%2e%2e/%2e%2e/x.png"]);
        Assert.Equal("not a site path", result.Skipped["/a/%5c..%5c..%5cy.png"]);
        Assert.Equal("not a site path", result.Skipped["/b%3Az.png"]);
        Assert.True(File.Exists(Path.Combine(_output, "assets", "site.css")));
        Assert.False(File.Exists(Path.Combine(Path.GetDirectoryName(_output)!, "x.png")));
    }

    [Fact]
    public void Policies_without_nonces_are_kept()
    {
        // Security audit INFO-02: with the page's nonce, only the blocks that carry it are allowed in the copy.
        var page = "<script nonce=\"n1\">ok()</script><textarea><script>evil()</script></textarea><style nonce=\"n1\">a{}</style><style>b{}</style>";
        Assert.Equal("script-src 'self' " + Hash("ok()") + "; style-src 'self' " + Hash("a{}"),
            WebStaticExporter.HashPolicy("script-src 'self' 'nonce-n1'; style-src 'self' 'nonce-n1'", page, "n1"));

        Assert.Equal("default-src 'self'; img-src 'self' data:", WebStaticExporter.HashPolicy("default-src 'self'; img-src 'self' data:", "<script>x</script>"));
        Assert.Equal("script-src 'self'; style-src 'self'", WebStaticExporter.HashPolicy("script-src 'self' 'nonce-abc' 'strict-dynamic'; style-src 'self' 'nonce-abc'", "<script src=\"/a.js\"></script>"));
    }
}
