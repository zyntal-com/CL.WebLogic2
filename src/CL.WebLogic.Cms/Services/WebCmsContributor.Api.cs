using System.Globalization;
using CL.WebLogic.Cms.Models;
using CL.WebLogic.Results;
using CL.WebLogic.Routing.Models;
using CL.WebLogic.Routing.Services;
using CL.WebLogic.Runtime.Models;
using CL.WebLogic.Security.Identity;
using CodeLogic.Core.Results;
using Microsoft.AspNetCore.Http;

namespace CL.WebLogic.Cms.Services;

public sealed partial class WebCmsContributor
{
    /// <summary>Body of the create and save calls.</summary>
    internal sealed record WriteRequest
    {
        public string? Type { get; init; }
        public string? Slug { get; init; }
        public string? Title { get; init; }
        public string? Summary { get; init; }
        public string? Body { get; init; }
        public Dictionary<string, string>? Fields { get; init; }
        public long Version { get; init; }
        public int? Revision { get; init; }
        public int? Minutes { get; init; }
    }

    private void MapApi(WebContributionBuilder builder, string api)
    {
        WebRouteBuilder Route(string pattern, WebRouteHandler handler, string method, string name) =>
            builder.Map(WebRouteKind.Api, api + pattern, handler, method).WithTags("CMS").WithName("weblogic.cms.api." + name).WithoutETag();

        // Delivery: published content.
        Route("/content/{type}", ListPublishedAsync, "GET", "content.list").AllowAnonymous();
        Route("/content/{type}/{slug}", GetPublishedAsync, "GET", "content.get").AllowAnonymous();

        // Management.
        Route("/entries", ListEntriesAsync, "GET", "entries.list").RequirePermissions(_options.EditPermission);
        Route("/entries", CreateAsync, "POST", "entries.create").RequirePermissions(_options.EditPermission);
        Route("/entries/{id}", GetEntryAsync, "GET", "entries.get").RequirePermissions(_options.EditPermission);
        Route("/entries/{id}", SaveAsync, "PUT", "entries.save").RequirePermissions(_options.EditPermission);
        Route("/entries/{id}/revisions", RevisionsAsync, "GET", "entries.revisions").RequirePermissions(_options.EditPermission);
        Route("/entries/{id}/preview", PreviewLinkAsync, "POST", "entries.preview").RequirePermissions(_options.EditPermission);
        Route("/entries/{id}/preview/revoke", (r, ct) => ChangeAsync(r, "revoke-previews", ct), "POST", "entries.preview.revoke").RequirePermissions(_options.EditPermission);
        Route("/entries/{id}/publish", (r, ct) => ChangeAsync(r, "publish", ct), "POST", "entries.publish").RequirePermissions(_options.PublishPermission);
        Route("/entries/{id}/unpublish", (r, ct) => ChangeAsync(r, "unpublish", ct), "POST", "entries.unpublish").RequirePermissions(_options.PublishPermission);
        Route("/entries/{id}/slug", (r, ct) => ChangeAsync(r, "slug", ct), "POST", "entries.slug").RequirePermissions(_options.PublishPermission);
        Route("/entries/{id}", DeleteAsync, "DELETE", "entries.delete").RequirePermissions(_options.PublishPermission);
    }

    // Tokens and API keys need the scope too, so a credential issued for something else cannot touch content.
    // Browser sessions (ambient credentials) are checked by permission alone.
    private static WebResult? ScopeProblem(WebRequestContext request, string? scope)
    {
        var identity = request.Identity;
        if (scope is null || !identity.IsAuthenticated || identity.IsAmbient || identity.Scopes.Contains(scope, StringComparer.Ordinal))
            return null;
        var problem = WebResult.Problem(StatusCodes.Status403Forbidden, detail: $"The credential needs the '{scope}' scope.");
        return identity.Scheme == WebAuthenticationSchemes.Bearer
            ? problem.WithHeader("WWW-Authenticate", $"Bearer error=\"insufficient_scope\", scope=\"{scope}\"")
            : problem;
    }

    private async ValueTask<WebResult> ListPublishedAsync(WebRequestContext request, CancellationToken cancellationToken)
    {
        if (ScopeProblem(request, _options.DeliveryScope) is { } problem)
            return problem;
        if (_options.FindType(request.GetRouteValue("type")) is not { } type)
            return WebResult.Problem(StatusCodes.Status404NotFound, detail: "Unknown content type.");
        var entries = await _store.ListAsync(new WebCmsQuery
        {
            TenantId = Tenant(request), Type = type.Name, Status = WebCmsEntryStatus.Published, Skip = Number(request, "skip", 0), Take = Math.Clamp(Number(request, "take", 20), 1, 100)
        }, cancellationToken).ConfigureAwait(false);
        Tag(request, WebCmsPublisher.AllTag, WebCmsPublisher.TypeTag(type.Name));
        return WebResult.Json(new { items = (await ReadableAsync(entries, request.HttpContext, cancellationToken).ConfigureAwait(false)).Select(Delivery).ToList() });
    }

    private async ValueTask<WebResult> GetPublishedAsync(WebRequestContext request, CancellationToken cancellationToken)
    {
        if (ScopeProblem(request, _options.DeliveryScope) is { } problem)
            return problem;
        if (_options.FindType(request.GetRouteValue("type")) is not { } type)
            return WebResult.Problem(StatusCodes.Status404NotFound, detail: "Unknown content type.");
        var (entry, redirect, target) = await _cms.ResolveWithTargetAsync(Tenant(request), type, request.GetRouteValue("slug") ?? "", cancellationToken).ConfigureAwait(false);
        if (entry?.Published is null || !await _access.CanReadAsync(entry, request.HttpContext, cancellationToken).ConfigureAwait(false))
            return redirect is null || target is null || !await _access.CanReadAsync(target, request.HttpContext, cancellationToken).ConfigureAwait(false)
                ? WebResult.Problem(StatusCodes.Status404NotFound, detail: "Not found.")
                : WebResult.Json(new { redirect }, StatusCodes.Status404NotFound);
        Tag(request, WebCmsPublisher.AllTag, WebCmsPublisher.EntryTag(entry.Id));
        return WebResult.Json(Delivery(entry));
    }

    private async ValueTask<WebResult> ListEntriesAsync(WebRequestContext request, CancellationToken cancellationToken)
    {
        if (ScopeProblem(request, _options.ManagementScope) is { } problem)
            return problem;
        WebCmsEntryStatus? status = Enum.TryParse<WebCmsEntryStatus>(request.GetQuery("status"), true, out var parsed) ? parsed : null;
        var entries = await _store.ListAsync(new WebCmsQuery
        {
            TenantId = Tenant(request), Type = request.GetQuery("type"), Status = status, Skip = Number(request, "skip", 0), Take = Math.Clamp(Number(request, "take", 50), 1, 500)
        }, cancellationToken).ConfigureAwait(false);
        return NoStore(WebResult.Json(new { items = entries }));
    }

    private async ValueTask<WebResult> CreateAsync(WebRequestContext request, CancellationToken cancellationToken)
    {
        if (ScopeProblem(request, _options.ManagementScope) is { } problem)
            return problem;
        var (valid, body) = await BodyAsync(request, cancellationToken).ConfigureAwait(false);
        if (!valid)
            return BadJson();
        if (body?.Type is null)
            return WebResult.Problem(StatusCodes.Status400BadRequest, detail: "type and title are required.");
        var result = await _cms.CreateAsync(Tenant(request), body.Type, body.Slug, Content(body), request.Identity.UserId, cancellationToken).ConfigureAwait(false);
        return Answer(result, StatusCodes.Status201Created);
    }

    private async ValueTask<WebResult> GetEntryAsync(WebRequestContext request, CancellationToken cancellationToken)
    {
        if (ScopeProblem(request, _options.ManagementScope) is { } problem)
            return problem;
        var entry = await _store.FindAsync(Tenant(request), request.GetRouteValue("id") ?? "", cancellationToken).ConfigureAwait(false);
        if (entry is null)
            return WebResult.Problem(StatusCodes.Status404NotFound, detail: "The entry does not exist.");
        var latest = await _store.FindRevisionAsync(entry.Id, entry.LatestRevision, cancellationToken).ConfigureAwait(false);
        return NoStore(WebResult.Json(new { entry, draft = latest?.Content }));
    }

    private async ValueTask<WebResult> SaveAsync(WebRequestContext request, CancellationToken cancellationToken)
    {
        if (ScopeProblem(request, _options.ManagementScope) is { } problem)
            return problem;
        var (valid, body) = await BodyAsync(request, cancellationToken).ConfigureAwait(false);
        if (!valid)
            return BadJson();
        if (body is null)
            return WebResult.Problem(StatusCodes.Status400BadRequest, detail: "A JSON body is required.");
        return Answer(await _cms.SaveDraftAsync(Tenant(request), request.GetRouteValue("id") ?? "", Content(body), body.Version, request.Identity.UserId, cancellationToken).ConfigureAwait(false));
    }

    private async ValueTask<WebResult> RevisionsAsync(WebRequestContext request, CancellationToken cancellationToken)
    {
        if (ScopeProblem(request, _options.ManagementScope) is { } problem)
            return problem;
        var entry = await _store.FindAsync(Tenant(request), request.GetRouteValue("id") ?? "", cancellationToken).ConfigureAwait(false);
        if (entry is null)
            return WebResult.Problem(StatusCodes.Status404NotFound, detail: "The entry does not exist.");
        var revisions = await _store.ListRevisionsAsync(entry.Id, cancellationToken).ConfigureAwait(false);
        return NoStore(WebResult.Json(new { items = revisions }));
    }

    private async ValueTask<WebResult> PreviewLinkAsync(WebRequestContext request, CancellationToken cancellationToken)
    {
        if (ScopeProblem(request, _options.ManagementScope) is { } problem)
            return problem;
        var (valid, read) = await BodyAsync(request, cancellationToken).ConfigureAwait(false);
        if (!valid)
            return BadJson();
        var body = read ?? new WriteRequest();
        var result = await _cms.CreatePreviewLinkAsync(Tenant(request), request.GetRouteValue("id") ?? "", body.Revision,
            body.Minutes is { } minutes ? TimeSpan.FromMinutes(minutes) : null, cancellationToken).ConfigureAwait(false);
        return result.IsSuccess ? NoStore(WebResult.Json(new { url = result.Value })) : WebResult.Problem(result.Error);
    }

    private async ValueTask<WebResult> ChangeAsync(WebRequestContext request, string change, CancellationToken cancellationToken)
    {
        if (ScopeProblem(request, _options.ManagementScope) is { } problem)
            return problem;
        var (valid, read) = await BodyAsync(request, cancellationToken).ConfigureAwait(false);
        if (!valid)
            return BadJson();
        var body = read ?? new WriteRequest();
        var tenant = Tenant(request);
        var id = request.GetRouteValue("id") ?? "";
        var result = change switch
        {
            "publish" => await _cms.PublishAsync(tenant, id, body.Revision, body.Version, cancellationToken).ConfigureAwait(false),
            "unpublish" => await _cms.UnpublishAsync(tenant, id, body.Version, cancellationToken).ConfigureAwait(false),
            "revoke-previews" => await _cms.RevokePreviewsAsync(tenant, id, body.Version, cancellationToken).ConfigureAwait(false),
            _ => await _cms.ChangeSlugAsync(tenant, id, body.Slug ?? "", body.Version, cancellationToken).ConfigureAwait(false)
        };
        return Answer(result);
    }

    // Malformed JSON is the client's mistake: a 400, not an exception.
    private static async Task<(bool Valid, WriteRequest? Body)> BodyAsync(WebRequestContext request, CancellationToken cancellationToken)
    {
        try
        {
            return (true, await request.ReadJsonAsync<WriteRequest>(cancellationToken).ConfigureAwait(false));
        }
        catch (System.Text.Json.JsonException)
        {
            return (false, null);
        }
    }

    private static ProblemResult BadJson() => WebResult.Problem(StatusCodes.Status400BadRequest, detail: "The body is not valid JSON.");

    private async ValueTask<WebResult> DeleteAsync(WebRequestContext request, CancellationToken cancellationToken)
    {
        if (ScopeProblem(request, _options.ManagementScope) is { } problem)
            return problem;
        var result = await _cms.DeleteAsync(Tenant(request), request.GetRouteValue("id") ?? "", cancellationToken).ConfigureAwait(false);
        return result.IsSuccess ? WebResult.NoContent() : WebResult.Problem(result.Error);
    }

    private static WebCmsContent Content(WriteRequest body) => new()
    {
        Title = body.Title ?? "",
        Summary = body.Summary,
        Body = body.Body ?? "",
        Fields = body.Fields ?? []
    };

    private object Delivery(WebCmsEntry entry) => new
    {
        id = entry.Id,
        type = entry.Type,
        slug = entry.Slug,
        url = _publisher.PathOf(entry),
        title = entry.Published!.Title,
        summary = entry.Published.Summary,
        body = entry.Published.Body,
        fields = entry.Published.Fields,
        revision = entry.PublishedRevision,
        publishedAt = entry.PublishedAt,
        firstPublishedAt = entry.FirstPublishedAt
    };

    private static WebResult Answer(Result<WebCmsEntry> result, int status = StatusCodes.Status200OK) =>
        result.IsSuccess ? NoStore(WebResult.Json(result.Value, status)) : WebResult.Problem(result.Error);

    private static WebResult NoStore(WebResult result) => result.WithHeader("Cache-Control", "no-store");

    private static int Number(WebRequestContext request, string name, int fallback) =>
        int.TryParse(request.GetQuery(name), NumberStyles.None, CultureInfo.InvariantCulture, out var value) ? value : fallback;
}
