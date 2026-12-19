using System.IO.Compression;
using System.Net.Http.Headers;
using System.Text;
using System.Text.Json;
using CL.WebLogic.Caching.Services;
using CL.WebLogic.Configuration.Models;
using CL.WebLogic.Hosting.Services;
using CL.WebLogic.IntegrationTests.Security;
using CL.WebLogic.Results;
using CL.WebLogic.Routing.Services;
using CL.WebLogic.Testing.Services;
using Microsoft.Extensions.DependencyInjection;

namespace CL.WebLogic.IntegrationTests.Caching;

public sealed class PerformanceTests
{
    private sealed class RecordingPurger : IWebCdnPurger
    {
        public List<string> Purged { get; } = [];

        public ValueTask PurgeTagsAsync(IReadOnlyList<string> tags, CancellationToken cancellationToken)
        {
            lock (Purged) Purged.AddRange(tags);
            return ValueTask.CompletedTask;
        }
    }

    private static async Task<WebLogicTestHost> StartAsync(Action<WebLogicConfig>? configure = null, RecordingPurger? purger = null)
    {
        var host = await SecurityTestSite.StartAsync(config =>
        {
            config.Theme.LocalPath = "themes/main";
            configure?.Invoke(config);
        }, web =>
        {
            web.AddOutputCachePolicy("posts", p => p.Tag("posts").Expire(TimeSpan.FromMinutes(5)));
            if (purger is not null)
                web.Services.AddSingleton<IWebCdnPurger>(purger);
            web.AddContributor(new DelegateContributor(b =>
            {
                b.MapPage("/home", (_, _) => ValueTask.FromResult<WebResult>(WebResult.Page("templates/home"))).AllowAnonymous();
                b.MapPage("/posts", (_, _) => ValueTask.FromResult<WebResult>(WebResult.Page("templates/home").WithHeader("Cache-Control", "public, max-age=60")))
                    .AllowAnonymous().WithOutputCache("posts");
            }), new Routing.Models.WebContributorDescriptor { Id = "tests.performance", Name = "Performance" });
        });
        host.WriteContentFile("themes/main/layouts/site.html",
            "<html><head><link rel=\"stylesheet\" href=\"{asset:site.css}\"><link rel=\"preload\" href=\"{asset:fonts/body.woff2}\"></head><body>{renderbody}</body></html>");
        host.WriteContentFile("themes/main/templates/home.html", "{layout:layouts/site}<h1>home</h1>");
        host.WriteContentFile("themes/main/assets/site.css", string.Concat(Enumerable.Repeat("body { margin: 0; padding: 0; color: #333; }\n", 200)));
        host.WriteContentFile("themes/main/assets/fonts/body.woff2", "font");
        return host;
    }

    [Fact]
    public async Task Html_pages_point_at_speculation_rules_and_preload_their_stylesheets_and_fonts()
    {
        await using var host = await StartAsync();
        using var page = await host.Client.GetAsync("/home");

        Assert.Equal("\"/_weblogic/speculation-rules.json\"", page.Headers.GetValues("Speculation-Rules").Single());
        var links = page.Headers.GetValues("Link").ToList();
        Assert.Contains(links, l => l.StartsWith("</assets/site.css?v=", StringComparison.Ordinal) && l.EndsWith("; rel=preload; as=style", StringComparison.Ordinal));
        Assert.Contains(links, l => l.Contains("/assets/fonts/body.woff2", StringComparison.Ordinal) && l.Contains("as=font; type=\"font/woff2\"; crossorigin", StringComparison.Ordinal));

        using var rules = await host.Client.GetAsync("/_weblogic/speculation-rules.json");
        Assert.Equal("application/speculationrules+json", rules.Content.Headers.ContentType?.MediaType);
        var json = JsonElement.Parse(await rules.Content.ReadAsStringAsync());
        var rule = json.GetProperty("prefetch")[0];
        Assert.Equal("moderate", rule.GetProperty("eagerness").GetString());
        var excluded = rule.GetProperty("where").GetProperty("and")[1].GetProperty("not").GetProperty("href_matches").EnumerateArray().Select(e => e.GetString()).ToList();
        Assert.Contains("/signout*", excluded);
        Assert.Contains("/account/*", excluded);

        // Assets and JSON get neither header.
        using var css = await host.Client.GetAsync("/assets/site.css");
        Assert.False(css.Headers.Contains("Speculation-Rules"));
    }

    [Fact]
    public async Task Speculation_rules_and_preload_hints_can_be_turned_off()
    {
        await using var host = await StartAsync(c =>
        {
            c.Performance.SpeculationRules = "off";
            c.Performance.PreloadHints = false;
        });
        using var page = await host.Client.GetAsync("/home");
        Assert.False(page.Headers.Contains("Speculation-Rules"));
        Assert.False(page.Headers.Contains("Link"));
        Assert.Equal(System.Net.HttpStatusCode.NotFound, (await host.Client.GetAsync("/_weblogic/speculation-rules.json")).StatusCode);
    }

    [Fact]
    public async Task Cached_pages_carry_cdn_tags_and_stale_while_revalidate_and_evicting_purges_the_cdn()
    {
        var purger = new RecordingPurger();
        await using var host = await StartAsync(c =>
        {
            c.Performance.CdnCacheTags = true;
            c.Performance.StaleWhileRevalidateSeconds = 30;
        }, purger);

        for (var i = 0; i < 2; i++)
        {
            using var response = await host.CreateClient().GetAsync("/posts");
            Assert.Equal("posts", response.Headers.GetValues("Cache-Tag").Single());
            Assert.Equal("posts", response.Headers.GetValues("Surrogate-Key").Single());
            Assert.Equal("public, max-age=60, stale-while-revalidate=30", response.Headers.CacheControl?.ToString());
        }

        // Pages that are not output-cached get no tags.
        using var home = await host.Client.GetAsync("/home");
        Assert.False(home.Headers.Contains("Cache-Tag"));

        await host.Services.GetRequiredService<IWebCacheInvalidator>().EvictTagsAsync(["posts"], CancellationToken.None);
        Assert.Equal(["posts"], purger.Purged);
    }

    [Fact]
    public async Task Theme_assets_are_served_precompressed_to_clients_that_accept_it()
    {
        await using var host = await StartAsync();
        var original = await host.Client.GetStringAsync("/assets/site.css");

        foreach (var (encoding, decompress) in new (string, Func<Stream, Stream>)[]
        {
            ("br", s => new BrotliStream(s, CompressionMode.Decompress)),
            ("gzip", s => new GZipStream(s, CompressionMode.Decompress))
        })
        {
            using var request = new HttpRequestMessage(HttpMethod.Get, "/assets/site.css");
            request.Headers.AcceptEncoding.Add(new StringWithQualityHeaderValue(encoding));
            using var response = await host.Client.SendAsync(request);
            Assert.Equal(encoding, response.Content.Headers.ContentEncoding.Single());
            Assert.Contains("Accept-Encoding", response.Headers.Vary);
            var bytes = await response.Content.ReadAsByteArrayAsync();
            Assert.True(bytes.Length < original.Length / 5);
            using var reader = new StreamReader(decompress(new MemoryStream(bytes)), Encoding.UTF8);
            Assert.Equal(original, await reader.ReadToEndAsync());
        }

        // Refused with q=0, or a range request: the plain file.
        using var refused = new HttpRequestMessage(HttpMethod.Get, "/assets/site.css");
        refused.Headers.TryAddWithoutValidation("Accept-Encoding", "br;q=0");
        using var plain = await host.Client.SendAsync(refused);
        Assert.Empty(plain.Content.Headers.ContentEncoding);
        Assert.Equal(original, await plain.Content.ReadAsStringAsync());

        // A tiny file is not worth compressing.
        using var font = new HttpRequestMessage(HttpMethod.Get, "/assets/fonts/body.woff2");
        font.Headers.AcceptEncoding.Add(new StringWithQualityHeaderValue("br"));
        Assert.Empty((await host.Client.SendAsync(font)).Content.Headers.ContentEncoding);
    }
}
