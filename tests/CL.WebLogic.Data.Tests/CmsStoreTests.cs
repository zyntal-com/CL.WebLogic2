using CL.WebLogic.Cms.Data.Stores;
using CL.WebLogic.Cms.Models;

namespace CL.WebLogic.Data.Tests;

/// <summary>The CMS store: slug claims, version checks, listing order, revisions and redirects.</summary>
[Collection(DataTestGroup.Name)]
public sealed class CmsStoreTests(DataFixture fixture)
{
    private static readonly DateTimeOffset Start = new(2026, 12, 1, 10, 0, 0, TimeSpan.Zero);

    private static (WebCmsEntry Entry, WebCmsRevision Revision) New(string tenant, string slug, int minutes = 0)
    {
        var entry = new WebCmsEntry
        {
            Id = Guid.CreateVersion7().ToString("N"),
            TenantId = tenant,
            Type = "post",
            Slug = slug,
            Title = "Title " + slug,
            CreatedAt = Start,
            UpdatedAt = Start.AddMinutes(minutes)
        };
        var content = new WebCmsContent { Title = entry.Title, Body = "<p>æøå ✓</p>", Fields = new Dictionary<string, string> { ["mood"] = "sunny" } };
        return (entry, new WebCmsRevision { EntryId = entry.Id, Number = 1, Content = content, CreatedAt = Start });
    }

    [Theory, MemberData(nameof(DataFixture.Providers), MemberType = typeof(DataFixture))]
    public async Task Slugs_are_unique_per_tenant_and_type_and_updates_check_the_version(string provider)
    {
        var store = new DataCmsStore(fixture.Db(provider));
        var tenant = "t-" + Guid.NewGuid().ToString("N")[..8];
        var (entry, revision) = New(tenant, "hello");
        Assert.True(await store.CreateAsync(entry, revision, default));
        var (twin, twinRevision) = New(tenant, "hello");
        Assert.False(await store.CreateAsync(twin, twinRevision, default));
        var (elsewhere, elsewhereRevision) = New(tenant + "x", "hello");
        Assert.True(await store.CreateAsync(elsewhere, elsewhereRevision, default));

        var found = (await store.FindBySlugAsync(tenant, "post", "hello", default))!;
        Assert.Equal(entry.Id, found.Id);
        Assert.Null(await store.FindAsync(tenant + "x", entry.Id, default)); // another tenant cannot read it by id
        Assert.Equal("<p>æøå ✓</p>", (await store.FindRevisionAsync(entry.Id, 1, default))!.Content.Body);

        Assert.Equal(1, found.Version);
        var published = found with { Version = 2, Status = WebCmsEntryStatus.Published, Published = revision.Content, PublishedRevision = 1, PublishedAt = Start };
        Assert.True(await store.UpdateAsync(published, 1, default));
        Assert.False(await store.UpdateAsync(published with { Version = 3 }, 1, default)); // stale

        // Renaming onto a taken slug fails without changing anything.
        var (other, otherRevision) = New(tenant, "other");
        Assert.True(await store.CreateAsync(other, otherRevision, default));
        Assert.False(await store.UpdateAsync(other with { Version = 2, Slug = "hello" }, 1, default));
        Assert.Equal("other", (await store.FindAsync(tenant, other.Id, default))!.Slug);

        var reread = (await store.FindAsync(tenant, entry.Id, default))!;
        Assert.Equal((WebCmsEntryStatus.Published, 2L, "sunny"), (reread.Status, reread.Version, reread.Published!.Fields["mood"]));
    }

    [Theory, MemberData(nameof(DataFixture.Providers), MemberType = typeof(DataFixture))]
    public async Task Listing_streaming_revisions_and_redirects(string provider)
    {
        var store = new DataCmsStore(fixture.Db(provider));
        var tenant = "t-" + Guid.NewGuid().ToString("N")[..8];
        List<WebCmsEntry> entries = [];
        for (var i = 0; i < 4; i++)
        {
            var (entry, revision) = New(tenant, "post-" + i, minutes: i);
            Assert.True(await store.CreateAsync(entry, revision, default));
            entries.Add(entry);
        }
        var publish = entries[1] with { Version = 2, Status = WebCmsEntryStatus.Published, PublishedAt = Start.AddHours(1), Published = new WebCmsContent { Title = "x" } };
        Assert.True(await store.UpdateAsync(publish, 1, default));

        var drafts = await store.ListAsync(new WebCmsQuery { TenantId = tenant, Status = WebCmsEntryStatus.Draft }, default);
        Assert.Equal(["post-3", "post-2", "post-0"], drafts.Select(e => e.Slug));
        Assert.Equal(["post-3", "post-2"], (await store.ListAsync(new WebCmsQuery { TenantId = tenant, Status = WebCmsEntryStatus.Draft, Take = 2 }, default)).Select(e => e.Slug));
        Assert.Equal("post-1", (await store.ListAsync(new WebCmsQuery { TenantId = tenant, Type = "post" }, default))[0].Slug);
        var streamed = new List<string>();
        await foreach (var entry in store.StreamPublishedAsync(tenant, default))
            streamed.Add(entry.Slug);
        Assert.Equal(["post-1"], streamed);

        var id = entries[0].Id;
        for (var number = 2; number <= 5; number++)
            await store.AddRevisionAsync(new WebCmsRevision { EntryId = id, Number = number, Content = new WebCmsContent { Title = "r" + number }, CreatedAt = Start }, default);
        await store.PruneRevisionsAsync(id, 4, keep: 2, default);
        Assert.Equal([5, 4, 2], (await store.ListRevisionsAsync(id, default)).Select(r => r.Number));

        await store.SaveRedirectAsync(new WebCmsRedirect { TenantId = tenant, Type = "post", FromSlug = "old", ToSlug = "post-0" }, default);
        await store.SaveRedirectAsync(new WebCmsRedirect { TenantId = tenant, Type = "post", FromSlug = "older", ToSlug = "post-0" }, default);
        await store.SaveRedirectAsync(new WebCmsRedirect { TenantId = tenant, Type = "post", FromSlug = "older", ToSlug = "post-2" }, default); // replaces
        Assert.Equal("post-0", (await store.FindRedirectAsync(tenant, "post", "old", default))!.ToSlug);
        Assert.Equal(["old"], (await store.ListRedirectsToAsync(tenant, "post", "post-0", default)).Select(r => r.FromSlug));
        Assert.Null(await store.FindRedirectAsync(tenant + "x", "post", "old", default));

        Assert.True(await store.DeleteAsync(tenant, id, default));
        Assert.Null(await store.FindRedirectAsync(tenant, "post", "old", default));
        Assert.Empty(await store.ListRevisionsAsync(id, default));
        Assert.False(await store.DeleteAsync(tenant, id, default));
        await store.DeleteRedirectAsync(tenant, "post", "older", default);
        Assert.Null(await store.FindRedirectAsync(tenant, "post", "older", default));
    }
}
