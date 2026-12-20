using System.Net;
using System.Net.Http.Json;
using CL.WebLogic.Cms.Hosting;
using CL.WebLogic.Cms.Models;
using CL.WebLogic.Cms.Services;
using Microsoft.AspNetCore.Http;
using Microsoft.Extensions.DependencyInjection;

namespace CL.WebLogic.Cms.Tests;

/// <summary>An app-supplied <see cref="IWebCmsEntryAccess"/> keeps entries away from readers on every public surface.</summary>
public sealed class CmsEntryAccessTests
{
    private const string Api = "/api/cms/v1";

    private static async Task<(string Id, long Version)> PublishedAsync(HttpClient editor, string slug, string visibility)
    {
        var created = await CmsTestSite.JsonAsync(await CmsTestSite.PostAsync(editor, Api + "/entries",
            new { type = "post", slug, title = "Title " + slug, body = "<p>Body</p>", fields = new { visibility } }));
        var id = created.GetProperty("id").GetString()!;
        var published = await CmsTestSite.JsonAsync(await CmsTestSite.PostAsync(editor, $"{Api}/entries/{id}/publish", new { version = created.GetProperty("version").GetInt64() }));
        return (id, published.GetProperty("version").GetInt64());
    }

    [Fact]
    public async Task Internal_entries_are_hidden_from_visitors_on_pages_listings_the_api_and_the_sitemap()
    {
        await using var site = await CmsTestSite.StartAsync(web => web.UseCmsEntryAccess<InternalOnlyAccess>());
        var editor = await site.EditorAsync();
        await PublishedAsync(editor, "open-article", "public");
        await PublishedAsync(editor, "staff-article", "internal");
        var visitor = site.Host.CreateClient();

        Assert.Equal(HttpStatusCode.OK, (await visitor.GetAsync("/blog/open-article")).StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, (await visitor.GetAsync("/blog/staff-article")).StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, (await visitor.GetAsync("/blog/staff-article.md")).StatusCode);
        var list = await visitor.GetStringAsync("/blog");
        Assert.Contains("open-article", list, StringComparison.Ordinal);
        Assert.DoesNotContain("staff-article", list, StringComparison.Ordinal);
        Assert.Equal(HttpStatusCode.NotFound, (await visitor.GetAsync(Api + "/content/post/staff-article")).StatusCode);
        var delivered = await visitor.GetStringAsync(Api + "/content/post");
        Assert.DoesNotContain("staff-article", delivered, StringComparison.Ordinal);
        var sitemap = await visitor.GetStringAsync("/sitemap.xml");
        Assert.Contains("open-article", sitemap, StringComparison.Ordinal);
        Assert.DoesNotContain("staff-article", sitemap, StringComparison.Ordinal);

        // A signed-in reader (the editor) sees it.
        Assert.Equal(HttpStatusCode.OK, (await editor.GetAsync("/blog/staff-article")).StatusCode);
        Assert.Contains("staff-article", await editor.GetStringAsync("/blog"), StringComparison.Ordinal);
    }

    [Fact]
    public async Task An_old_slug_only_redirects_readers_who_may_read_the_entry_and_only_while_it_is_published() // security audit MED-20
    {
        await using var site = await CmsTestSite.StartAsync(web => web.UseCmsEntryAccess<InternalOnlyAccess>());
        var editor = await site.EditorAsync();
        async Task<long> RenameAsync(string id, string slug, long version) =>
            (await CmsTestSite.JsonAsync(await CmsTestSite.PostAsync(editor, $"{Api}/entries/{id}/slug", new { slug, version }))).GetProperty("version").GetInt64();
        var visitor = site.Host.CreateClient();

        var (staffId, staffVersion) = await PublishedAsync(editor, "staff-old", "internal");
        await RenameAsync(staffId, "staff-new-secret", staffVersion);
        using (var hidden = await visitor.GetAsync("/blog/staff-old"))
        {
            Assert.Equal(HttpStatusCode.NotFound, hidden.StatusCode);
            Assert.Null(hidden.Headers.Location);
        }
        using (var hiddenApi = await visitor.GetAsync(Api + "/content/post/staff-old"))
            Assert.DoesNotContain("staff-new-secret", await hiddenApi.Content.ReadAsStringAsync(), StringComparison.Ordinal);
        Assert.Equal(HttpStatusCode.MovedPermanently, (await editor.GetAsync("/blog/staff-old")).StatusCode);

        var (openId, openVersion) = await PublishedAsync(editor, "open-old", "public");
        openVersion = await RenameAsync(openId, "open-new", openVersion);
        Assert.Equal(HttpStatusCode.MovedPermanently, (await visitor.GetAsync("/blog/open-old")).StatusCode);
        await CmsTestSite.PostAsync(editor, $"{Api}/entries/{openId}/unpublish", new { version = openVersion });
        using var takenDown = await visitor.GetAsync("/blog/open-old");
        Assert.Equal(HttpStatusCode.NotFound, takenDown.StatusCode);
        Assert.Null(takenDown.Headers.Location);
    }

    [Fact]
    public async Task Regression_A_custom_access_rule_turns_off_the_output_cache() // security audit MED-20 item 2
    {
        // The "page" type has an output-cache policy: a page cached for an intranet visitor reached everyone.
        await using var site = await CmsTestSite.StartAsync(web => web.UseCmsEntryAccess<IntranetAccess>());
        var editor = await site.EditorAsync();
        var created = await CmsTestSite.JsonAsync(await CmsTestSite.PostAsync(editor, Api + "/entries",
            new { type = "page", slug = "handbook", title = "Handbook", body = "<p>Body</p>", fields = new { visibility = "internal" } }));
        await CmsTestSite.PostAsync(editor, $"{Api}/entries/{created.GetProperty("id").GetString()}/publish", new { version = created.GetProperty("version").GetInt64() });

        using var intranet = new HttpRequestMessage(HttpMethod.Get, "/handbook");
        intranet.Headers.Add("X-Intranet", "1");
        Assert.Equal(HttpStatusCode.OK, (await site.Host.CreateClient().SendAsync(intranet)).StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, (await site.Host.CreateClient().GetAsync("/handbook")).StatusCode);
    }

    [Fact]
    public async Task With_open_access_cms_pages_are_still_output_cached()
    {
        await using var site = await CmsTestSite.StartAsync();
        var editor = await site.EditorAsync();
        var created = await CmsTestSite.JsonAsync(await CmsTestSite.PostAsync(editor, Api + "/entries",
            new { type = "page", slug = "about", title = "About", body = "<p>Body</p>" }));
        await CmsTestSite.PostAsync(editor, $"{Api}/entries/{created.GetProperty("id").GetString()}/publish", new { version = created.GetProperty("version").GetInt64() });

        var route = site.Host.Services.GetRequiredService<CL.WebLogic.Routing.Services.WebRouteRegistry>().Routes.Single(r => r.Metadata.Name == "weblogic.cms.page");
        Assert.Equal("cms-pages", route.Metadata.OutputCachePolicy);
    }

    [Fact]
    public async Task Without_a_policy_every_published_entry_stays_public()
    {
        await using var site = await CmsTestSite.StartAsync();
        var editor = await site.EditorAsync();
        await PublishedAsync(editor, "staff-article", "internal");
        Assert.Equal(HttpStatusCode.OK, (await site.Host.CreateClient().GetAsync("/blog/staff-article")).StatusCode);
    }
}

/// <summary>Entries whose <c>visibility</c> field is <c>internal</c> are only for requests from the intranet (a request property, not the identity).</summary>
internal sealed class IntranetAccess : IWebCmsEntryAccess
{
    public ValueTask<bool> CanReadAsync(WebCmsEntry entry, HttpContext? httpContext, CancellationToken cancellationToken)
    {
        var internalOnly = entry.Published!.Fields.TryGetValue("visibility", out var v) && v?.ToString() == "internal";
        return ValueTask.FromResult(!internalOnly || httpContext?.Request.Headers["X-Intranet"].ToString() == "1");
    }
}

/// <summary>Entries whose <c>visibility</c> field is <c>internal</c> are for signed-in readers only.</summary>
internal sealed class InternalOnlyAccess : IWebCmsEntryAccess
{
    public ValueTask<bool> CanReadAsync(WebCmsEntry entry, HttpContext? httpContext, CancellationToken cancellationToken)
    {
        var internalOnly = entry.Published!.Fields.TryGetValue("visibility", out var v) && v?.ToString() == "internal";
        return ValueTask.FromResult(!internalOnly || httpContext?.User.Identity?.IsAuthenticated == true);
    }
}
