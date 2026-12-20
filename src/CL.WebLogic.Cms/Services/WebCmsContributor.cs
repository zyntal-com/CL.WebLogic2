using System.Globalization;
using CL.WebLogic.Cms.Models;
using CL.WebLogic.Cms.Stores;
using CL.WebLogic.Results;
using CL.WebLogic.Routing;
using CL.WebLogic.Routing.Models;
using CL.WebLogic.Routing.Services;
using CL.WebLogic.Runtime.Models;
using CL.WebLogic.Security.Identity;
using CL.WebLogic.Security.Pipeline;
using CL.WebLogic.Templates.Escaping;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.OutputCaching;

namespace CL.WebLogic.Cms.Services;

/// <summary>
/// The CMS routes: each type's entries (and listing), the preview page, and the JSON API (published content for
/// anyone, management for editors).
/// </summary>
public sealed partial class WebCmsContributor : IWebContributor
{
    private readonly WebCmsOptions _options;
    private readonly WebCmsService _cms;
    private readonly IWebCmsStore _store;
    private readonly WebCmsPublisher _publisher;
    private readonly IWebCmsEntryAccess _access;

    /// <summary>Creates the contributor.</summary>
    public WebCmsContributor(WebCmsOptions options, WebCmsService cms, IWebCmsStore store, WebCmsPublisher publisher, IWebCmsEntryAccess? access = null)
    {
        _options = options ?? throw new ArgumentNullException(nameof(options));
        _cms = cms ?? throw new ArgumentNullException(nameof(cms));
        _store = store ?? throw new ArgumentNullException(nameof(store));
        _publisher = publisher ?? throw new ArgumentNullException(nameof(publisher));
        _access = access ?? new WebCmsOpenAccess();
    }

    /// <summary>Descriptor.</summary>
    public static WebContributorDescriptor Descriptor { get; } = new()
    {
        Id = "weblogic.cms",
        Name = "CMS",
        Kind = "System",
        Description = "Content pages, previews and the content API."
    };

    /// <inheritdoc/>
    public Task ContributeAsync(WebContributionBuilder builder, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(builder);
        // Only when the access rule answers every anonymous visitor alike: a page cached for one would otherwise reach another.
        var cacheable = _access.SameForEveryAnonymousReader;
        foreach (var type in _options.Types)
        {
            var captured = type;
            var entry = builder.Map(WebRouteKind.Page, type.PathPrefix + "/{slug}", (r, ct) => EntryPageAsync(r, captured, ct), "GET")
                .AllowAnonymous().WithMarkdown(type.Markdown).WithName("weblogic.cms." + type.Name).WithTags("CMS");
            if (cacheable && type.OutputCachePolicy is { } policy)
                entry.WithOutputCache(policy);
            if (type.ListTemplate is not null && type.PathPrefix.Length > 0)
            {
                var list = builder.Map(WebRouteKind.Page, type.PathPrefix, (r, ct) => ListPageAsync(r, captured, ct), "GET")
                    .AllowAnonymous().WithMarkdown(type.Markdown).WithName("weblogic.cms." + type.Name + ".list").WithTags("CMS");
                if (cacheable && type.OutputCachePolicy is { } listPolicy)
                    list.WithOutputCache(listPolicy);
            }
        }
        builder.Map(WebRouteKind.Page, _options.PreviewPath, PreviewAsync, "GET")
            .AllowAnonymous().ExcludeFromOpenApi().WithoutETag().WithRobots("noindex, nofollow").WithName("weblogic.cms.preview");
        if (_options.ApiPath is { } api)
            MapApi(builder, api);
        return Task.CompletedTask;
    }

    private static string Tenant(WebRequestContext request) => WebSecurityContext.Get(request.HttpContext)?.TenantId ?? "";

    private async ValueTask<WebResult> EntryPageAsync(WebRequestContext request, WebCmsType type, CancellationToken cancellationToken)
    {
        var slug = request.GetRouteValue("slug") ?? "";
        var (entry, redirect, target) = await _cms.ResolveWithTargetAsync(Tenant(request), type, slug, cancellationToken).ConfigureAwait(false);
        // A redirect tells where the entry lives now: only to readers who may read it there.
        if (redirect is not null && target is not null && await _access.CanReadAsync(target, request.HttpContext, cancellationToken).ConfigureAwait(false))
            return WebResult.Redirect(redirect, permanent: true);
        if (entry?.Published is not { } content || !await _access.CanReadAsync(entry, request.HttpContext, cancellationToken).ConfigureAwait(false))
            return WebResult.Status(StatusCodes.Status404NotFound);
        Tag(request, WebCmsPublisher.AllTag, WebCmsPublisher.EntryTag(entry.Id));
        return WebResult.Page(type.Template, new Dictionary<string, object?>
        {
            ["entry"] = View(entry, content, entry.PublishedRevision ?? 0),
            ["preview"] = false
        }, new WebPageMeta { Title = content.Title, Description = content.Summary });
    }

    private async ValueTask<WebResult> ListPageAsync(WebRequestContext request, WebCmsType type, CancellationToken cancellationToken)
    {
        var page = int.TryParse(request.GetQuery("page"), NumberStyles.None, CultureInfo.InvariantCulture, out var number) && number is > 0 and < 10_000 ? number : 1;
        var entries = await _store.ListAsync(new WebCmsQuery
        {
            TenantId = Tenant(request), Type = type.Name, Status = WebCmsEntryStatus.Published, Skip = (page - 1) * type.PageSize, Take = type.PageSize + 1
        }, cancellationToken).ConfigureAwait(false);
        Tag(request, WebCmsPublisher.AllTag, WebCmsPublisher.TypeTag(type.Name));
        return WebResult.Page(type.ListTemplate!, new Dictionary<string, object?>
        {
            ["entries"] = (await ReadableAsync(entries.Take(type.PageSize), request.HttpContext, cancellationToken).ConfigureAwait(false)).Select(e => View(e, e.Published!, e.PublishedRevision ?? 0)).ToList(),
            ["page"] = page,
            ["previous"] = page > 1 ? page - 1 : null,
            ["next"] = entries.Count > type.PageSize ? page + 1 : null
        });
    }

    // Anyone with the link sees that revision, but nothing caches it, indexes it or leaks the link onwards.
    private async ValueTask<WebResult> PreviewAsync(WebRequestContext request, CancellationToken cancellationToken)
    {
        request.Security.OverrideHeader("Referrer-Policy", "no-referrer");
        var preview = await _cms.ReadPreviewAsync(request.GetQuery("token"), Tenant(request), cancellationToken).ConfigureAwait(false);
        WebResult result;
        if (preview is not { } found || _options.FindType(found.Entry.Type) is not { } type)
        {
            result = WebResult.Status(StatusCodes.Status404NotFound);
        }
        else
        {
            result = WebResult.Page(type.Template, new Dictionary<string, object?>
            {
                ["entry"] = View(found.Entry, found.Revision.Content, found.Revision.Number),
                ["preview"] = true
            }, new WebPageMeta { Title = found.Revision.Content.Title, Robots = "noindex, nofollow" });
        }
        return result.WithHeader("Cache-Control", "no-store")
            .WithHeader("X-Robots-Tag", "noindex, nofollow");
    }

    // Published entries the reader may see (the access policy decides; a filtered page can hold fewer than PageSize).
    private async Task<List<WebCmsEntry>> ReadableAsync(IEnumerable<WebCmsEntry> entries, HttpContext httpContext, CancellationToken cancellationToken)
    {
        var readable = new List<WebCmsEntry>();
        foreach (var e in entries)
        {
            if (e.Published is not null && await _access.CanReadAsync(e, httpContext, cancellationToken).ConfigureAwait(false))
                readable.Add(e);
        }

        return readable;
    }

    // Tags the response for the output cache (and so for CDN purges).
    private static void Tag(WebRequestContext request, params string[] tags)
    {
        if (request.HttpContext.Features.Get<IOutputCacheFeature>()?.Context is { } cache)
        {
            foreach (var tag in tags)
                cache.Tags.Add(tag);
        }
    }

    private Dictionary<string, object?> View(WebCmsEntry entry, WebCmsContent content, int revision) => new()
    {
        ["id"] = entry.Id,
        ["type"] = entry.Type,
        ["slug"] = entry.Slug,
        ["url"] = _publisher.PathOf(entry),
        ["title"] = content.Title,
        ["summary"] = content.Summary,
        ["body"] = new WebHtml(content.Body),
        ["fields"] = content.Fields,
        ["revision"] = revision,
        ["published_at"] = entry.PublishedAt,
        ["updated_at"] = entry.UpdatedAt
    };
}
