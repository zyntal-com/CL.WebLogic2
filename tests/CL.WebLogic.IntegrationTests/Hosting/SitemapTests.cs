using System.IO.Compression;
using System.Net;
using System.Net.Http.Headers;
using System.Text.Json;
using System.Xml.Linq;
using CL.WebLogic.Configuration.Models;
using CL.WebLogic.Hosting.Services;
using CL.WebLogic.Results;
using CL.WebLogic.Routing.Services;
using CL.WebLogic.Seo.Models;
using CL.WebLogic.Seo.Services;
using CL.WebLogic.Testing.Services;
using Microsoft.Extensions.DependencyInjection;

namespace CL.WebLogic.IntegrationTests.Hosting;

public sealed class SitemapTests
{
    private static readonly XNamespace Ns = "http://www.sitemaps.org/schemas/sitemap/0.9";

    [Fact]
    public async Task NotRegistered_ServesNeitherFile()
    {
        await using var host = await StartAsync(sitemap: false);

        Assert.Equal(HttpStatusCode.NotFound, (await host.Client.GetAsync("/sitemap.xml")).StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, (await host.Client.GetAsync("/robots.txt")).StatusCode);
    }

    [Fact]
    public async Task Sitemap_ListsAnonymousStaticPages_AndProviderEntries()
    {
        await using var host = await StartAsync();

        var response = await host.Client.GetAsync("/sitemap.xml");
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        Assert.Equal("application/xml", response.Content.Headers.ContentType?.MediaType);
        Assert.Equal("public, max-age=3600", response.Headers.CacheControl?.ToString());

        var doc = XDocument.Parse(await response.Content.ReadAsStringAsync());
        var locs = doc.Root!.Elements(Ns + "url").Select(u => (string)u.Element(Ns + "loc")!).ToList();
        Assert.Equal(
        [
            "https://example.test/",
            "https://example.test/about",
            "https://example.test/about/team",
            "https://example.test/posts/a&b",
            "https://example.test/posts/%3Cscript%3E%20x"
        ], locs);

        var post = doc.Root.Elements(Ns + "url").Single(u => ((string)u.Element(Ns + "loc")!).EndsWith("a&b", StringComparison.Ordinal));
        Assert.Equal("2026-01-02T03:04:05Z", (string)post.Element(Ns + "lastmod")!);
        Assert.Equal("weekly", (string)post.Element(Ns + "changefreq")!);
        Assert.Equal("1.0", (string)post.Element(Ns + "priority")!);
    }

    [Fact]
    public async Task Sitemap_GetsTheXmlPolicy_SoTheBrowserCanShowIt()
    {
        await using var host = await StartAsync();

        // The site policy allows only nonced styles, which breaks the browser's XML viewer; the XML policy allows inline
        // styles but no script at all.
        var csp = (await host.Client.GetAsync("/sitemap.xml")).Headers.GetValues("Content-Security-Policy").Single();
        Assert.StartsWith("default-src 'none'; style-src 'unsafe-inline'", csp, StringComparison.Ordinal);
        Assert.Contains("sandbox", csp, StringComparison.Ordinal);
        Assert.Contains("frame-ancestors 'none'", csp, StringComparison.Ordinal);
        Assert.DoesNotContain("nonce-", csp, StringComparison.Ordinal);
        Assert.DoesNotContain("script-src", csp, StringComparison.Ordinal);

        var page = (await host.Client.GetAsync("/")).Headers.GetValues("Content-Security-Policy").Single();
        Assert.Contains("'nonce-", page, StringComparison.Ordinal);
    }

    [Fact]
    public async Task Sitemap_UsesPublicBaseUrl_NeverTheHostHeader()
    {
        await using var host = await StartAsync();
        using var request = new HttpRequestMessage(HttpMethod.Get, "/sitemap.xml");
        request.Headers.Host = "evil.example";

        var response = await host.Client.SendAsync(request);
        var body = await response.Content.ReadAsStringAsync();

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        Assert.Contains("https://example.test/about", body, StringComparison.Ordinal);
        Assert.DoesNotContain("evil.example", body, StringComparison.Ordinal);
    }

    [Fact]
    public async Task Robots_HasAppTextAndSitemapLine()
    {
        await using var host = await StartAsync();

        var response = await host.Client.GetAsync("/robots.txt");

        Assert.Equal("text/plain", response.Content.Headers.ContentType?.MediaType);
        Assert.Equal("User-agent: *\nDisallow: /admin/\n\nSitemap: https://example.test/sitemap.xml\n", await response.Content.ReadAsStringAsync());
    }

    [Fact]
    public async Task WithoutPublicBaseUrl_SitemapIs404_AndRobotsHasNoSitemapLine()
    {
        await using var host = await StartAsync(baseUrl: "");

        Assert.Equal(HttpStatusCode.NotFound, (await host.Client.GetAsync("/sitemap.xml")).StatusCode);
        Assert.Equal("User-agent: *\nDisallow: /admin/\n", await host.Client.GetStringAsync("/robots.txt"));
    }

    private static readonly XNamespace Xhtml = "http://www.w3.org/1999/xhtml";
    private static readonly XNamespace Image = "http://www.google.com/schemas/sitemap-image/1.1";

    [Fact]
    public async Task Changefreq_and_priority_are_left_out_unless_asked_for()
    {
        await using var host = await StartAsync(configure: o => o.WriteChangeFrequencyAndPriority = false);
        var body = await host.Client.GetStringAsync("/sitemap.xml");
        Assert.Contains("<lastmod>2026-01-02T03:04:05Z</lastmod>", body, StringComparison.Ordinal);
        Assert.DoesNotContain("changefreq", body, StringComparison.Ordinal);
        Assert.DoesNotContain("priority", body, StringComparison.Ordinal);
    }

    [Fact]
    public async Task Large_sitemaps_become_an_index_of_streamed_files()
    {
        await using var host = await StartAsync(configure: o => o.MaxEntries = 2, more: true);

        var index = XDocument.Parse(await host.Client.GetStringAsync("/sitemap.xml"));
        Assert.Equal(Ns + "sitemapindex", index.Root!.Name);
        // 5 listed + 3 from the streaming provider = 8 URLs → 4 files.
        Assert.Equal(["https://example.test/sitemap-1.xml", "https://example.test/sitemap-2.xml", "https://example.test/sitemap-3.xml", "https://example.test/sitemap-4.xml"],
            index.Root.Elements(Ns + "sitemap").Select(e => (string)e.Element(Ns + "loc")!));

        var all = new List<string>();
        for (var i = 1; i <= 4; i++)
        {
            var file = XDocument.Parse(await host.Client.GetStringAsync($"/sitemap-{i}.xml"));
            all.AddRange(file.Root!.Elements(Ns + "url").Select(u => (string)u.Element(Ns + "loc")!));
        }
        Assert.Equal(8, all.Count);
        Assert.Equal(8, all.Distinct().Count());
        Assert.Equal("https://example.test/shop/2", all[^1]);
        Assert.Equal(HttpStatusCode.NotFound, (await host.Client.GetAsync("/sitemap-5.xml")).StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, (await host.Client.GetAsync("/sitemap-0.xml")).StatusCode);

        // A site that fits in one file has no numbered files.
        await using var small = await StartAsync();
        Assert.Equal(HttpStatusCode.NotFound, (await small.Client.GetAsync("/sitemap-1.xml")).StatusCode);
    }

    [Fact]
    public async Task The_catalog_is_counted_once_per_cache_period_and_past_the_end_is_404_without_a_scan() // L23
    {
        var counter = new CountingProvider();
        await using var host = await StartAsync(configure: o =>
        {
            o.MaxEntries = 2;
            o.ServeHtml = true;
            o.HtmlPageSize = 3;
        }, services: s => s.AddSingleton<IWebSitemapProvider>(counter));

        Assert.Contains("<sitemapindex", await host.Client.GetStringAsync("/sitemap.xml"), StringComparison.Ordinal);
        var scans = counter.Scans;
        Assert.Contains("<sitemapindex", await host.Client.GetStringAsync("/sitemap.xml"), StringComparison.Ordinal);
        Assert.Equal(HttpStatusCode.NotFound, (await host.Client.GetAsync("/sitemap-999.xml")).StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, (await host.Client.GetAsync("/sitemap?page=99999")).StatusCode);
        Assert.Equal(scans, counter.Scans); // answered from the cached count

        Assert.Contains("<urlset", await host.Client.GetStringAsync("/sitemap-8.xml"), StringComparison.Ordinal);
        Assert.Equal(scans + 1, counter.Scans); // a real file still streams its entries
    }

    private sealed class CountingProvider : IWebSitemapProvider
    {
        private int _scans;

        public int Scans => Volatile.Read(ref _scans);

        public async IAsyncEnumerable<WebSitemapEntry> StreamEntriesAsync(WebSitemapRequest request, [System.Runtime.CompilerServices.EnumeratorCancellation] CancellationToken cancellationToken)
        {
            Interlocked.Increment(ref _scans);
            for (var i = 0; i < 20; i++)
            {
                await Task.Yield();
                yield return new WebSitemapEntry { Path = "/item/" + i };
            }
        }
    }

    [Fact]
    public async Task Entries_carry_language_versions_and_images_and_gzip_is_used_when_accepted()
    {
        await using var host = await StartAsync(more: true);
        using var request = new HttpRequestMessage(HttpMethod.Get, "/sitemap.xml");
        request.Headers.AcceptEncoding.Add(new StringWithQualityHeaderValue("gzip"));
        using var response = await host.Client.SendAsync(request);
        Assert.Equal("gzip", response.Content.Headers.ContentEncoding.Single());
        await using var gzip = new GZipStream(await response.Content.ReadAsStreamAsync(), CompressionMode.Decompress);
        var doc = XDocument.Load(gzip);

        var shop = doc.Root!.Elements(Ns + "url").Single(u => (string)u.Element(Ns + "loc")! == "https://example.test/shop/0");
        Assert.Equal([("da", "https://example.test/da/shop/0"), ("x-default", "https://example.test/shop/0"), ("de", "https://example.de/shop/0")],
            shop.Elements(Xhtml + "link").Select(l => ((string)l.Attribute("hreflang")!, (string)l.Attribute("href")!)));
        Assert.Equal(["https://example.test/img/0.png", "https://cdn.example.com/0.jpg"],
            shop.Elements(Image + "image").Select(i => (string)i.Element(Image + "loc")!));
    }

    [Fact]
    public async Task The_html_sitemap_lists_pages_for_people()
    {
        await using var host = await StartAsync(configure: o =>
        {
            o.ServeHtml = true;
            o.HtmlPageSize = 3;
        }, more: true);

        using var first = await host.Client.GetAsync("/sitemap");
        var html = await first.Content.ReadAsStringAsync();
        Assert.Equal("noindex, follow", first.Headers.GetValues("X-Robots-Tag").Single());
        Assert.Contains("<li><a href=\"/\">/</a></li>", html, StringComparison.Ordinal);
        Assert.Contains("<li><a href=\"/about\">/about</a></li>", html, StringComparison.Ordinal);
        Assert.Contains("<a rel=\"next\" href=\"/sitemap?page=2\">", html, StringComparison.Ordinal);
        Assert.DoesNotContain("<script", html, StringComparison.Ordinal);

        var last = await host.Client.GetStringAsync("/sitemap?page=3");
        Assert.Contains("Shop &lt;2&gt;", last, StringComparison.Ordinal);
        Assert.DoesNotContain("rel=\"next\"", last, StringComparison.Ordinal);
        Assert.Equal(HttpStatusCode.NotFound, (await host.Client.GetAsync("/sitemap?page=9")).StatusCode);
        Assert.DoesNotContain("/sitemap<", await host.Client.GetStringAsync("/sitemap.xml"), StringComparison.Ordinal);
    }

    [Fact]
    public async Task IndexNow_posts_changed_urls_in_one_batch_and_serves_its_key()
    {
        var posts = new List<JsonElement>();
        var handler = new RecordingHandler(posts);
        await using var host = await StartAsync(configure: o =>
        {
            o.IndexNowKey = "a1b2c3d4e5f6";
            o.IndexNowDelaySeconds = 0;
        }, services: s => s.AddHttpClient(WebIndexNowService.HttpClientName).ConfigurePrimaryHttpMessageHandler(() => handler));

        Assert.Equal("a1b2c3d4e5f6", await host.Client.GetStringAsync("/a1b2c3d4e5f6.txt"));

        host.Services.GetRequiredService<IWebIndexNow>().Submit(["/posts/one", "/posts/one", "https://example.test/posts/two", "https://evil.example/x", "//evil.example/y"]);
        for (var i = 0; i < 100 && handler.Count == 0; i++)
            await Task.Delay(20);

        var post = Assert.Single(posts);
        Assert.Equal("example.test", post.GetProperty("host").GetString());
        Assert.Equal("a1b2c3d4e5f6", post.GetProperty("key").GetString());
        Assert.Equal("https://example.test/a1b2c3d4e5f6.txt", post.GetProperty("keyLocation").GetString());
        Assert.Equal(["https://example.test/posts/one", "https://example.test/posts/two"], post.GetProperty("urlList").EnumerateArray().Select(u => u.GetString()));
        Assert.Equal("https://api.indexnow.org/indexnow", handler.LastUri?.ToString());
    }

    private sealed class RecordingHandler(List<JsonElement> posts) : HttpMessageHandler
    {
        public int Count { get { lock (posts) return posts.Count; } }

        public Uri? LastUri { get; private set; }

        protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
        {
            LastUri = request.RequestUri;
            var json = JsonElement.Parse(await request.Content!.ReadAsStringAsync(cancellationToken));
            lock (posts) posts.Add(json);
            return new HttpResponseMessage(HttpStatusCode.OK);
        }
    }

    private sealed class ShopProvider : IWebSitemapProvider
    {
        public async IAsyncEnumerable<WebSitemapEntry> StreamEntriesAsync(WebSitemapRequest request, [System.Runtime.CompilerServices.EnumeratorCancellation] CancellationToken cancellationToken)
        {
            for (var i = 0; i < 3; i++)
            {
                await Task.Yield();
                yield return new WebSitemapEntry
                {
                    Path = "/shop/" + i,
                    Title = "Shop <" + i + ">",
                    Alternates = [new("da", "/da/shop/" + i), new("x-default", "/shop/" + i), new("de", "https://example.de/shop/" + i), new("bad lang", "/x"), new("fr", "http://insecure.example/x")],
                    Images = ["/img/" + i + ".png", "https://cdn.example.com/" + i + ".jpg", "javascript:alert(1)"]
                };
            }
        }
    }

    private static Task<WebLogicTestHost> StartAsync(bool sitemap = true, string baseUrl = "https://example.test/", Action<WebSitemapOptions>? configure = null,
        bool more = false, Action<IServiceCollection>? services = null) =>
        WebLogicTestHost.StartAsync(new WebLogicTestHostOptions
        {
            Config = new WebLogicConfig { PublicBaseUrl = baseUrl },
            ConfigureWebLogic = web =>
            {
                web.AddContributor(new DelegateContributor(b =>
                {
                    static ValueTask<WebResult> Ok(Runtime.Models.WebRequestContext r, CancellationToken c) => ValueTask.FromResult<WebResult>(WebResult.Html("ok"));
                    b.MapPage("/", Ok).AllowAnonymous();
                    b.MapPage("/about", Ok).AllowAnonymous();
                    b.MapGroup("/about").AllowAnonymous().MapPage("team", Ok);
                    b.MapPage("/posts/{slug}", Ok).AllowAnonymous();
                    b.MapPage("/account", Ok);
                    b.MapPage("/members", Ok).AllowAnonymous().RequireGroups("members");
                    b.MapPage("/login", Ok).AllowAnonymous().WithTags(WebSitemapOptions.ExcludeTag);
                    b.MapPage("/drafts/one", Ok).AllowAnonymous();
                    b.MapPage("/contact", Ok, "POST").AllowAnonymous();
                    b.MapApi("/api/status", Ok).AllowAnonymous();
                }));
                if (!sitemap)
                    return;
                web.AddSitemap(o =>
                {
                    o.ExcludePaths.Add("/drafts/**");
                    o.RobotsText = "User-agent: *\r\nDisallow: /admin/";
                    o.WriteChangeFrequencyAndPriority = true;
                    configure?.Invoke(o);
                }).UseSitemapProvider<PostsProvider>();
                if (more)
                    web.AddSitemapProvider<ShopProvider>();
                services?.Invoke(web.Services);
            }
        });

    private sealed class PostsProvider : IWebSitemapProvider
    {
        public ValueTask<IReadOnlyList<WebSitemapEntry>> GetEntriesAsync(CancellationToken cancellationToken) =>
            ValueTask.FromResult<IReadOnlyList<WebSitemapEntry>>(
            [
                new WebSitemapEntry
                {
                    Path = "/posts/a&b",
                    LastModified = new DateTimeOffset(2026, 1, 2, 4, 4, 5, TimeSpan.FromHours(1)),
                    ChangeFrequency = WebSitemapChangeFrequency.Weekly,
                    Priority = 7
                },
                new WebSitemapEntry { Path = "/posts/<script> x" },
                new WebSitemapEntry { Path = "https://evil.example/x" },
                new WebSitemapEntry { Path = "//evil.example/x" },
                new WebSitemapEntry { Path = "/drafts/two" },
                new WebSitemapEntry { Path = "/about" }
            ]);
    }
}
