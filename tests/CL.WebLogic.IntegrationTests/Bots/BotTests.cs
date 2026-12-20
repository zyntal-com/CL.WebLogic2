using System.Net;
using CL.WebLogic.Bots.Services;
using CL.WebLogic.Configuration.Models;
using CL.WebLogic.Hosting.Services;
using CL.WebLogic.IntegrationTests.Security;
using CL.WebLogic.Results;
using CL.WebLogic.Routing.Services;
using CL.WebLogic.Seo.Models;
using CL.WebLogic.Testing.Services;
using Microsoft.Extensions.DependencyInjection;

namespace CL.WebLogic.IntegrationTests.Bots;

public sealed class BotTests
{
    private static readonly string[] Pages = ["/a", "/b", "/c"];

    private sealed class NoDns : IWebBotDns
    {
        public Task<string?> ReverseAsync(IPAddress address, CancellationToken cancellationToken) =>
            Task.FromResult<string?>(address.ToString() == "66.249.66.1" ? "crawl-66-249-66-1.googlebot.com" : null);

        public Task<IPAddress[]> ForwardAsync(string host, CancellationToken cancellationToken) =>
            Task.FromResult(host == "crawl-66-249-66-1.googlebot.com" ? new[] { IPAddress.Parse("66.249.66.1") } : []);
    }

    private sealed class NoRanges : IWebBotRangeSource
    {
        public Task<IReadOnlyList<IPNetwork>> FetchAsync(string url, CancellationToken cancellationToken) =>
            Task.FromException<IReadOnlyList<IPNetwork>>(new HttpRequestException("offline"));
    }

    private static async Task<WebLogicTestHost> StartAsync(Action<WebLogicConfig>? configure = null)
    {
        var host = await SecurityTestSite.StartAsync(config =>
        {
            config.PublicBaseUrl = "https://example.com";
            config.SiteName = "Example";
            config.Theme.LocalPath = "themes/main";
            config.Security.ForwardedHeaders.Enabled = true;
            config.Security.ForwardedHeaders.TrustedProxies.Add("127.0.0.1");
            config.Bots.AiTraining = "disallow";
            config.Bots.ContentSignals = true;
            configure?.Invoke(config);
        }, web =>
        {
            web.Services.AddSingleton<IWebBotDns, NoDns>();
            web.Services.AddSingleton<IWebBotRangeSource, NoRanges>();
            web.AddSitemap(o => o.RobotsText = "User-agent: *\nDisallow: /search\n");
            web.AddLlmsTxt(o =>
            {
                o.Summary = "A test site.";
                o.Sections["Optional"] = [new WebSitemapEntry { Path = "https://docs.example.com/", Title = "Docs", Description = "Reference" }];
            });
            web.AddContributor(new DelegateContributor(b =>
            {
                b.MapPage("/about", (_, _) => ValueTask.FromResult<WebResult>(WebResult.Page("templates/about"))).AllowAnonymous().WithMarkdown();
                b.MapPage("/docs/{name}", (_, _) => ValueTask.FromResult<WebResult>(WebResult.Page("templates/about"))).AllowAnonymous().WithMarkdown();
                b.MapPage("/plain", (_, _) => ValueTask.FromResult<WebResult>(WebResult.Page("templates/about"))).AllowAnonymous().WithRobots("noai, noimageai");
                b.MapPage("/private", (_, _) => ValueTask.FromResult<WebResult>(WebResult.Page("templates/about"))).WithRobots("all").WithMarkdown();
            }), new Routing.Models.WebContributorDescriptor { Id = "tests.bots", Name = "Bots" });
        });
        host.WriteContentFile("themes/main/templates/about.html",
            "<html><head><title>About</title></head><body><nav><a href=\"/\">Home</a></nav><main><h1>About us</h1><p>We make <strong>things</strong>.</p></main></body></html>");
        return host;
    }

    [Fact]
    public async Task Regression_noindex_pages_stay_out_and_llms_txt_is_not_cut_at_the_sitemap_file_size()
    {
        // Found by the Docker smoke test: llms.txt listed only MaxEntries pages (one sitemap file's worth) and
        // included pages that ask not to be indexed, such as the CMS preview.
        await using var host = await SecurityTestSite.StartAsync(config =>
        {
            config.PublicBaseUrl = "https://example.com";
            config.Theme.LocalPath = "themes/main";
        }, web =>
        {
            web.AddSitemap(o => o.MaxEntries = 1);
            web.AddLlmsTxt();
            web.AddContributor(new DelegateContributor(b =>
            {
                foreach (var path in Pages)
                    b.MapPage(path, (_, _) => ValueTask.FromResult<WebResult>(WebResult.Text("x"))).AllowAnonymous();
                b.MapPage("/preview", (_, _) => ValueTask.FromResult<WebResult>(WebResult.Text("x"))).AllowAnonymous().WithRobots("noindex, nofollow");
            }), new Routing.Models.WebContributorDescriptor { Id = "tests.llms", Name = "llms" });
        });

        var llms = await host.Client.GetStringAsync("/llms.txt");
        Assert.Contains("(https://example.com/a)", llms);
        Assert.Contains("(https://example.com/c)", llms);
        Assert.DoesNotContain("/preview", llms);
        var index = await host.Client.GetStringAsync("/sitemap.xml");
        Assert.Contains("<sitemapindex", index);
        var files = string.Concat(await Task.WhenAll(Enumerable.Range(1, 4).Select(i => host.Client.GetStringAsync($"/sitemap-{i}.xml"))));
        Assert.DoesNotContain("/preview", files);
    }

    [Fact]
    public async Task Llms_txt_titles_and_descriptions_stay_text() // L22
    {
        await using var host = await SecurityTestSite.StartAsync(config =>
        {
            config.PublicBaseUrl = "https://example.com";
            config.Theme.LocalPath = "themes/main";
        }, web => web.AddLlmsTxt(o =>
        {
            o.IncludeSitemapPages = false;
            o.Sections["More"] = [new WebSitemapEntry { Path = "/x", Title = "a](javascript:alert(1)) <img src=x onerror=y>", Description = "[b](javascript:z) <script>" }];
        }));

        var llms = await host.Client.GetStringAsync("/llms.txt");
        Assert.Contains("- [a\\]\\(javascript:alert\\(1\\)\\) \\<img src=x onerror=y\\>](https://example.com/x): \\[b\\]\\(javascript:z\\) \\<script\\>\n", llms);
    }

    [Fact]
    public async Task Robots_txt_blocks_ai_training_and_llms_txt_lists_markdown_pages()
    {
        await using var host = await StartAsync();

        var robots = await host.Client.GetStringAsync("/robots.txt");
        Assert.Contains("User-agent: GPTBot\n", robots);
        Assert.Contains("User-agent: *\nContent-Signal: search=yes, ai-input=yes, ai-train=no\nDisallow: /search\n", robots);
        Assert.DoesNotContain("/private", robots);
        Assert.EndsWith("Sitemap: https://example.com/sitemap.xml\n", robots);

        using var llms = await host.Client.GetAsync("/llms.txt");
        Assert.Equal("text/markdown", llms.Content.Headers.ContentType?.MediaType);
        var text = await llms.Content.ReadAsStringAsync();
        Assert.StartsWith("# Example\n\n> A test site.\n\n## Pages\n\n", text);
        Assert.Contains("- [/about](https://example.com/about.md)\n", text);
        Assert.Contains("- [/plain](https://example.com/plain)\n", text);
        Assert.DoesNotContain("/private", text);
        Assert.Contains("## Optional\n\n- [Docs](https://docs.example.com/): Reference\n", text);
    }

    [Fact]
    public async Task Link_headers_keep_the_path_escaped() // security audit MED-14
    {
        await using var host = await StartAsync();

        using var page = await host.Client.GetAsync("/docs/a%3E;%20rel=preload;%20x=%3C");
        Assert.Equal(HttpStatusCode.OK, page.StatusCode);
        var link = Assert.Single(page.Headers.GetValues("Link"), l => l.Contains("text/markdown"));
        Assert.StartsWith("</docs/a%3E;%20rel=preload;%20x=%3C.md>; rel=\"alternate\"", link);

        using var markdown = await host.Client.GetAsync("/docs/a%3E;%20rel=preload.md");
        Assert.Contains(markdown.Headers.GetValues("Link"), l => l.StartsWith("<https://example.com/docs/a%3E;%20rel=preload>;", StringComparison.Ordinal));
    }

    [Fact]
    public async Task Pages_with_markdown_have_an_md_version_and_link_to_it()
    {
        await using var host = await StartAsync(c => c.Bots.MarkdownForAcceptHeader = true);

        using var page = await host.Client.GetAsync("/about");
        Assert.Contains("</about.md>; rel=\"alternate\"; type=\"text/markdown\"", page.Headers.GetValues("Link"));

        using var markdown = await host.Client.GetAsync("/about.md");
        Assert.Equal(HttpStatusCode.OK, markdown.StatusCode);
        Assert.Equal("text/markdown", markdown.Content.Headers.ContentType?.MediaType);
        Assert.Equal("# About us\n\nWe make **things**.\n", await markdown.Content.ReadAsStringAsync());
        Assert.Contains("<https://example.com/about>; rel=\"canonical\"", markdown.Headers.GetValues("Link"));
        Assert.True(markdown.Headers.Contains("Content-Security-Policy"));

        using var request = new HttpRequestMessage(HttpMethod.Get, "/about");
        request.Headers.TryAddWithoutValidation("Accept", "text/markdown, text/html;q=0.9");
        request.Headers.TryAddWithoutValidation("Accept-Encoding", "br");
        using var negotiated = await host.Client.SendAsync(request);
        Assert.Equal("text/markdown", negotiated.Content.Headers.ContentType?.MediaType);
        Assert.Contains("Accept", negotiated.Headers.Vary);

        // No Markdown version for other pages, and a protected page's version still needs sign-in.
        Assert.NotEqual("text/markdown", (await host.Client.GetAsync("/plain.md")).Content.Headers.ContentType?.MediaType);
        using var privateMarkdown = await host.Client.GetAsync("/private.md");
        Assert.NotEqual(HttpStatusCode.OK, privateMarkdown.StatusCode);
    }

    [Fact]
    public async Task Robots_headers_keep_protected_and_system_pages_out_of_indexes()
    {
        await using var host = await StartAsync();
        Assert.Equal("noai, noimageai", (await host.Client.GetAsync("/plain")).Headers.GetValues("X-Robots-Tag").Single());
        Assert.False((await host.Client.GetAsync("/about")).Headers.Contains("X-Robots-Tag"));
        Assert.Equal("noindex, nofollow", (await host.Client.GetAsync("/private")).Headers.GetValues("X-Robots-Tag").Single());
        Assert.Equal("noindex, nofollow", (await host.Client.GetAsync("/_weblogic/csrf")).Headers.GetValues("X-Robots-Tag").Single());
    }

    [Fact]
    public async Task Fake_crawlers_from_public_addresses_are_refused()
    {
        await using var host = await StartAsync();
        async Task<HttpStatusCode> AsGooglebot(string ip)
        {
            using var request = new HttpRequestMessage(HttpMethod.Get, "/about");
            request.Headers.TryAddWithoutValidation("User-Agent", "Mozilla/5.0 (compatible; Googlebot/2.1; +http://www.google.com/bot.html)");
            request.Headers.TryAddWithoutValidation("X-Forwarded-For", ip);
            return (await host.CreateClient().SendAsync(request)).StatusCode;
        }

        Assert.Equal(HttpStatusCode.OK, await AsGooglebot("66.249.66.1"));     // forward-confirmed reverse DNS
        Assert.Equal(HttpStatusCode.Forbidden, await AsGooglebot("8.8.4.4")); // no googlebot.com PTR
        Assert.Equal(HttpStatusCode.OK, await AsGooglebot("10.0.0.7"));        // private: never refused

        await using var lenient = await StartAsync(c => c.Bots.RefuseFakeCrawlers = false);
        using var request = new HttpRequestMessage(HttpMethod.Get, "/about");
        request.Headers.TryAddWithoutValidation("User-Agent", "Googlebot/2.1");
        request.Headers.TryAddWithoutValidation("X-Forwarded-For", "8.8.4.4");
        Assert.Equal(HttpStatusCode.OK, (await lenient.CreateClient().SendAsync(request)).StatusCode);
    }
}
