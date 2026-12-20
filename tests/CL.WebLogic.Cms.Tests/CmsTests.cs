using System.Net;
using System.Security.Cryptography;
using System.Text;
using System.Net.Http.Json;
using System.Text.Json;
using CL.WebLogic.Cms.Models;
using CL.WebLogic.Cms.Services;
using CL.WebLogic.Cms.Stores;
using Microsoft.Extensions.DependencyInjection;

namespace CL.WebLogic.Cms.Tests;

public sealed class CmsTests
{
    private const string Api = "/api/cms/v1";

    private static async Task<(string Id, long Version)> CreateAsync(HttpClient editor, string type, string slug, string title, string body = "<p>Hi</p>")
    {
        var created = await CmsTestSite.JsonAsync(await CmsTestSite.PostAsync(editor, Api + "/entries", new { type, slug, title, body, summary = "About " + title, fields = new { mood = "sunny" } }));
        return (created.GetProperty("id").GetString()!, created.GetProperty("version").GetInt64());
    }

    private static async Task<long> PublishAsync(HttpClient editor, string id, long version) =>
        (await CmsTestSite.JsonAsync(await CmsTestSite.PostAsync(editor, $"{Api}/entries/{id}/publish", new { version }))).GetProperty("version").GetInt64();

    [Fact]
    public async Task Drafts_stay_hidden_until_published_and_bodies_are_sanitized()
    {
        await using var site = await CmsTestSite.StartAsync();
        var editor = await site.EditorAsync();
        var (id, version) = await CreateAsync(editor, "post", "hello", "Hello", "<p onclick=\"x()\">Hi <script>alert(1)</script><b>there</b></p>");
        var visitor = site.Host.CreateClient();

        Assert.Equal(HttpStatusCode.NotFound, (await visitor.GetAsync("/blog/hello")).StatusCode);
        version = await PublishAsync(editor, id, version);

        var html = await visitor.GetStringAsync("/blog/hello");
        Assert.Contains("<h1>Hello</h1>", html, StringComparison.Ordinal);
        Assert.Contains("<b>there</b>", html, StringComparison.Ordinal);
        Assert.DoesNotContain("<script>alert", html, StringComparison.Ordinal);
        Assert.DoesNotContain("onclick", html, StringComparison.Ordinal);
        Assert.Contains("<p>sunny</p>", html, StringComparison.Ordinal);

        // A new draft does not change the live page until it is published.
        var saved = await CmsTestSite.JsonAsync(await editor.PutAsJsonAsync($"{Api}/entries/{id}", new { title = "Hello again", body = "<p>v2</p>", version }));
        Assert.Contains("<h1>Hello</h1>", await visitor.GetStringAsync("/blog/hello"), StringComparison.Ordinal);
        await PublishAsync(editor, id, saved.GetProperty("version").GetInt64());
        Assert.Contains("<h1>Hello again</h1>", await visitor.GetStringAsync("/blog/hello"), StringComparison.Ordinal);

        // The listing, the delivery API and the Markdown copy see it too.
        Assert.Contains("<a href=\"/blog/hello\">Hello again</a>", await visitor.GetStringAsync("/blog"), StringComparison.Ordinal);
        var delivered = await CmsTestSite.JsonAsync(await visitor.GetAsync(Api + "/content/post/hello"));
        Assert.Equal("<p>v2</p>", delivered.GetProperty("body").GetString());
        Assert.Contains("# Hello again", await visitor.GetStringAsync("/blog/hello.md"), StringComparison.Ordinal);
    }

    [Fact]
    public async Task Cached_pages_change_as_soon_as_a_new_revision_is_published()
    {
        await using var site = await CmsTestSite.StartAsync();
        var editor = await site.EditorAsync();
        var (id, version) = await CreateAsync(editor, "page", "cached", "First");
        version = await PublishAsync(editor, id, version);
        var visitor = site.Host.CreateClient();
        Assert.Contains("<h1>First</h1>", await visitor.GetStringAsync("/cached"), StringComparison.Ordinal);
        var cached = await visitor.GetAsync("/cached");
        Assert.True(cached.Headers.Age is not null || cached.Headers.Contains("X-Cache"), "the second request is served from the output cache");

        var saved = await CmsTestSite.JsonAsync(await editor.PutAsJsonAsync($"{Api}/entries/{id}", new { title = "Second", version }));
        Assert.Contains("<h1>First</h1>", await visitor.GetStringAsync("/cached"), StringComparison.Ordinal); // drafts don't evict
        await PublishAsync(editor, id, saved.GetProperty("version").GetInt64());
        Assert.Contains("<h1>Second</h1>", await visitor.GetStringAsync("/cached"), StringComparison.Ordinal);
    }

    [Fact]
    public async Task Stale_versions_and_taken_slugs_are_conflicts_and_permissions_are_enforced()
    {
        await using var site = await CmsTestSite.StartAsync();
        var editor = await site.EditorAsync();
        var (id, version) = await CreateAsync(editor, "page", "about", "About");

        var stale = await editor.PutAsJsonAsync($"{Api}/entries/{id}", new { title = "x", version = version + 5 });
        Assert.Equal(HttpStatusCode.Conflict, stale.StatusCode);
        var taken = await CmsTestSite.PostAsync(editor, Api + "/entries", new { type = "page", slug = "about", title = "Other" });
        Assert.Equal(HttpStatusCode.Conflict, taken.StatusCode);
        var badSlug = await CmsTestSite.PostAsync(editor, Api + "/entries", new { type = "page", slug = "Not OK", title = "Other" });
        Assert.Equal(HttpStatusCode.BadRequest, badSlug.StatusCode);

        // A writer may edit but not publish; a visitor may do neither.
        var writer = await site.EditorAsync("writer");
        Assert.Equal(HttpStatusCode.OK, (await writer.PutAsJsonAsync($"{Api}/entries/{id}", new { title = "About us", version })).StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden, (await CmsTestSite.PostAsync(writer, $"{Api}/entries/{id}/publish", new { version = version + 1 })).StatusCode);
        Assert.NotEqual(HttpStatusCode.OK, (await site.Host.CreateClient().GetAsync(Api + "/entries")).StatusCode);
    }

    [Fact]
    public async Task Api_keys_and_tokens_need_the_management_scope_as_well_as_the_permission()
    {
        await using var site = await CmsTestSite.StartAsync();
        var keys = site.Host.Services.GetRequiredService<CL.WebLogic.Auth.ApiKeys.WebApiKeyService>();
        async Task<HttpStatusCode> CreateWithKeyAsync(params string[] scopes)
        {
            var key = (await keys.CreateAsync(new CL.WebLogic.Auth.ApiKeys.WebApiKeyRequest { Name = "ci", Permissions = ["cms.edit"], Scopes = scopes }, default)).PlainTextKey;
            var client = site.Host.CreateClient();
            client.DefaultRequestHeaders.Add("X-Api-Key", key);
            var response = await client.PostAsJsonAsync(Api + "/entries", new { type = "page", title = "By key " + Guid.NewGuid().ToString("N")[..6] });
            return response.StatusCode;
        }

        Assert.Equal(HttpStatusCode.Forbidden, await CreateWithKeyAsync("orders:read"));
        Assert.Equal(HttpStatusCode.Created, await CreateWithKeyAsync("cms:write"));
    }

    [Fact]
    public async Task Slug_history_is_flattened_so_every_old_url_redirects_once_to_the_live_one()
    {
        await using var site = await CmsTestSite.StartAsync();
        var editor = await site.EditorAsync();
        var (id, version) = await CreateAsync(editor, "post", "first", "Post");
        version = await PublishAsync(editor, id, version);

        async Task<long> RenameAsync(string slug, long v) =>
            (await CmsTestSite.JsonAsync(await CmsTestSite.PostAsync(editor, $"{Api}/entries/{id}/slug", new { slug, version = v }))).GetProperty("version").GetInt64();

        version = await RenameAsync("second", version);
        version = await RenameAsync("third", version);
        var visitor = site.Host.CreateClient();
        foreach (var old in new[] { "first", "second" })
        {
            var response = await visitor.GetAsync("/blog/" + old);
            Assert.Equal(HttpStatusCode.MovedPermanently, response.StatusCode);
            Assert.Equal("/blog/third", response.Headers.Location!.OriginalString);
        }

        // Back to the first slug: it is live again, and nothing redirects to itself or in a circle.
        await RenameAsync("first", version);
        Assert.Equal(HttpStatusCode.OK, (await visitor.GetAsync("/blog/first")).StatusCode);
        foreach (var old in new[] { "second", "third" })
            Assert.Equal("/blog/first", (await visitor.GetAsync("/blog/" + old)).Headers.Location!.OriginalString);
        var store = site.Host.Services.GetRequiredService<IWebCmsStore>();
        Assert.Null(await store.FindRedirectAsync("", "post", "first", CancellationToken.None));

        // Another entry can take an old slug: the redirect gives way.
        var (otherId, otherVersion) = await CreateAsync(editor, "post", "second", "Other");
        await PublishAsync(editor, otherId, otherVersion);
        Assert.Contains("<h1>Other</h1>", await visitor.GetStringAsync("/blog/second"), StringComparison.Ordinal);
    }

    [Fact]
    public async Task Preview_links_show_one_revision_privately_and_only_for_their_tenant()
    {
        await using var site = await CmsTestSite.StartAsync();
        var editor = await site.EditorAsync();
        var (id, version) = await CreateAsync(editor, "page", "draft", "Secret plans");
        await editor.PutAsJsonAsync($"{Api}/entries/{id}", new { title = "Secret plans v2", version });

        var link = (await CmsTestSite.JsonAsync(await CmsTestSite.PostAsync(editor, $"{Api}/entries/{id}/preview", new { revision = 1 }))).GetProperty("url").GetString()!;
        var visitor = site.Host.CreateClient();
        var response = await visitor.GetAsync(link);
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        var html = await response.Content.ReadAsStringAsync();
        Assert.Contains("<h1>Secret plans</h1>", html, StringComparison.Ordinal);
        Assert.Contains("PREVIEW r1", html, StringComparison.Ordinal);
        Assert.Equal("no-store", response.Headers.CacheControl!.ToString());
        Assert.Equal("noindex, nofollow", response.Headers.GetValues("X-Robots-Tag").Single());
        Assert.Equal("no-referrer", response.Headers.GetValues("Referrer-Policy").Single());

        Assert.Equal(HttpStatusCode.NotFound, (await visitor.GetAsync(link + "x")).StatusCode);
        var cms = site.Host.Services.GetRequiredService<WebCmsService>();
        var token = Uri.UnescapeDataString(link[(link.IndexOf("token=", StringComparison.Ordinal) + 6)..]);
        Assert.NotNull(await cms.ReadPreviewAsync(token, "", CancellationToken.None));
        Assert.Null(await cms.ReadPreviewAsync(token, "other-tenant", CancellationToken.None));
        Assert.False((await cms.CreatePreviewLinkAsync("", id, null, TimeSpan.FromDays(30), CancellationToken.None)).IsSuccess);
    }

    [Fact]
    public async Task Preview_links_can_be_revoked_and_stop_when_the_entry_is_unpublished() // security audit LOW-09
    {
        await using var site = await CmsTestSite.StartAsync();
        var editor = await site.EditorAsync();
        var visitor = site.Host.CreateClient();
        async Task<string> LinkAsync(string id) =>
            (await CmsTestSite.JsonAsync(await CmsTestSite.PostAsync(editor, $"{Api}/entries/{id}/preview", new { }))).GetProperty("url").GetString()!;
        async Task<long> VersionAsync(string id) =>
            (await CmsTestSite.JsonAsync(await editor.GetAsync($"{Api}/entries/{id}"))).GetProperty("entry").GetProperty("version").GetInt64();

        var (draftId, _) = await CreateAsync(editor, "page", "plans", "Plans");
        var draftLink = await LinkAsync(draftId);
        Assert.Equal(HttpStatusCode.OK, (await visitor.GetAsync(draftLink)).StatusCode);
        await CmsTestSite.JsonAsync(await CmsTestSite.PostAsync(editor, $"{Api}/entries/{draftId}/preview/revoke", new { version = await VersionAsync(draftId) }));
        Assert.Equal(HttpStatusCode.NotFound, (await visitor.GetAsync(draftLink)).StatusCode);

        var (postId, postVersion) = await CreateAsync(editor, "post", "story", "Story");
        postVersion = await PublishAsync(editor, postId, postVersion);
        var postLink = await LinkAsync(postId);
        Assert.Equal(HttpStatusCode.OK, (await visitor.GetAsync(postLink)).StatusCode);
        await CmsTestSite.JsonAsync(await CmsTestSite.PostAsync(editor, $"{Api}/entries/{postId}/unpublish", new { version = await VersionAsync(postId) }));
        Assert.Equal(HttpStatusCode.NotFound, (await visitor.GetAsync(postLink)).StatusCode);

        // Malformed JSON is a client mistake, not a server error.
        using var bad = await editor.PostAsync($"{Api}/entries", new StringContent("{not json", System.Text.Encoding.UTF8, "application/json"));
        Assert.Equal(HttpStatusCode.BadRequest, bad.StatusCode);
    }

    [Fact]
    public async Task Publishing_purges_tags_lists_the_entry_submits_index_now_and_sends_signed_webhooks()
    {
        await using var site = await CmsTestSite.StartAsync();
        var editor = await site.EditorAsync();
        var (id, version) = await CreateAsync(editor, "post", "news", "News");
        Assert.Empty(site.Recorded.Webhooks); // "saved" is not subscribed
        await PublishAsync(editor, id, version);

        Assert.Contains(WebCmsPublisher.EntryTag(id), site.Recorded.Purged);
        Assert.Contains(WebCmsPublisher.SitemapTag, site.Recorded.Purged);
        Assert.Equal(["/blog/news"], site.Recorded.IndexNow);
        Assert.Contains("<loc>https://site.test/blog/news</loc>", await site.Host.Client.GetStringAsync("/sitemap.xml"), StringComparison.Ordinal);

        var hook = Assert.Single(site.Recorded.Webhooks);
        Assert.Equal("https://hooks.test/cms", hook.Url.AbsoluteUri);
        var body = Encoding.UTF8.GetString(hook.Body);
        using var json = JsonDocument.Parse(body);
        Assert.Equal("cms.entry.published", json.RootElement.GetProperty("event").GetString());
        Assert.Equal("https://site.test/blog/news", json.RootElement.GetProperty("url").GetString());
        var signature = hook.Headers["WebLogic-Signature"];
        var timestamp = signature.Split(',')[0][2..];
        var expected = Convert.ToHexStringLower(HMACSHA256.HashData(Encoding.UTF8.GetBytes(CmsTestSite.WebhookSecret), Encoding.UTF8.GetBytes(timestamp + "." + body)));
        Assert.Equal("t=" + timestamp + ",v1=" + expected, signature);
    }

    [Theory]
    [InlineData("Hello, Wörld!", "hello-world")]
    [InlineData("  --  ", "entry")]
    [InlineData("Ærø 2026: what's new?", "r-2026-what-s-new")]
    public void Slugs_are_made_from_titles(string title, string slug)
    {
        Assert.Equal(slug, WebCmsSlugs.FromTitle(title));
        Assert.True(WebCmsSlugs.IsValid(slug));
    }

    [Fact]
    public void Invalid_settings_are_refused()
    {
        var options = new WebCmsOptions();
        options.AddType(new WebCmsType { Name = "Post", PathPrefix = "blog/", Template = "" }).AddWebhook("http://x.test", "short");
        var error = Assert.Throws<InvalidOperationException>(options.Validate);
        Assert.Contains("type name 'Post'", error.Message, StringComparison.Ordinal);
        Assert.Contains("PathPrefix", error.Message, StringComparison.Ordinal);
        Assert.Contains("https URL", error.Message, StringComparison.Ordinal);
        Assert.Contains("secret of at least 32", error.Message, StringComparison.Ordinal);
    }
}
