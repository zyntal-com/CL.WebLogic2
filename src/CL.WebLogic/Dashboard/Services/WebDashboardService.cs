using System.Text;
using System.Text.Json;
using CL.WebLogic.Runtime.Services;
using CL.WebLogic.Dashboard.Models;
using CL.WebLogic.Security.Authorization;
using CL.WebLogic.Security.Pipeline;
using CL.WebLogic.Templates.Escaping;
using CL.WebLogic.Widgets.Services;
using CodeLogic.Core.Results;
using Microsoft.AspNetCore.Http;

namespace CL.WebLogic.Dashboard.Services;

/// <summary>
/// Reads, saves and renders dashboards through the app's store. Keys are validated, the owner
/// comes from <see cref="IWebDashboardOwnerResolver"/>, and saved items must name existing
/// dashboard widgets the caller may use.
/// </summary>
public sealed class WebDashboardService
{
    private const int MaxParameters = 20;
    private const int MaxParameterLength = 500;

    private readonly IWebDashboardLayoutStore _store;
    private readonly IWebDashboardOwnerResolver _owners;
    private readonly IWebDashboardDefaults _defaults;
    private readonly WebWidgetRegistry _widgets;
    private readonly WebWidgetRenderer _renderer;
    private readonly WebAccessEvaluator _access;

    /// <summary>Creates the service.</summary>
    public WebDashboardService(IWebDashboardLayoutStore store, IWebDashboardOwnerResolver owners, IWebDashboardDefaults defaults,
        WebWidgetRegistry widgets, WebWidgetRenderer renderer, WebAccessEvaluator access)
    {
        _store = store ?? throw new ArgumentNullException(nameof(store));
        _owners = owners ?? throw new ArgumentNullException(nameof(owners));
        _defaults = defaults ?? throw new ArgumentNullException(nameof(defaults));
        _widgets = widgets ?? throw new ArgumentNullException(nameof(widgets));
        _renderer = renderer ?? throw new ArgumentNullException(nameof(renderer));
        _access = access ?? throw new ArgumentNullException(nameof(access));
    }

    /// <summary>The caller's layout of <paramref name="dashboardKey"/> (stored, or the defaults with version 0).</summary>
    public async Task<Result<WebDashboardLayout>> GetAsync(HttpContext httpContext, string dashboardKey, CancellationToken cancellationToken)
    {
        var owner = await OwnerAsync(httpContext, dashboardKey, cancellationToken).ConfigureAwait(false);
        if (owner.IsFailure)
            return Result<WebDashboardLayout>.Failure(owner.Error!);
        var layout = await FullLayoutAsync(owner.Value!, dashboardKey, cancellationToken).ConfigureAwait(false);
        // Only what the caller may see: restricted widgets, their instance ids and parameters stay out of the answer.
        return Result<WebDashboardLayout>.Success(await VisibleAsync(httpContext, layout, cancellationToken).ConfigureAwait(false));
    }

    /// <summary>
    /// Validates and saves the caller's items. Stored items the caller cannot see (see
    /// <see cref="GetAsync"/>) were never sent to the client, so they are kept as they were, in
    /// their zone and at their position. The result holds only what the caller may see.
    /// </summary>
    public async Task<Result<WebDashboardLayout>> SaveAsync(HttpContext httpContext, string dashboardKey, IReadOnlyList<WebDashboardItem> items, long expectedVersion, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(items);
        var owner = await OwnerAsync(httpContext, dashboardKey, cancellationToken).ConfigureAwait(false);
        if (owner.IsFailure)
            return Result<WebDashboardLayout>.Failure(owner.Error!);
        if (items.Count > WebDashboardLayouts.MaxItems)
            return Invalid($"A dashboard holds at most {WebDashboardLayouts.MaxItems} items.");

        var security = WebSecurityContext.Get(httpContext);
        foreach (var item in items)
        {
            // JSON can carry nulls where the model has none: refuse them rather than fail later.
            if (item is null || string.IsNullOrEmpty(item.WidgetName) || item.InstanceId is null || item.Parameters is null)
                return Invalid("Every item needs a widget name, an instance id (empty for a new item) and parameters.");
            var widget = _widgets.Find(item.WidgetName);
            if (widget is null || !widget.Dashboard)
                return Invalid($"'{item.WidgetName}' is not a dashboard widget.");
            if (!await AllowsAsync(security, widget, cancellationToken).ConfigureAwait(false))
                return Invalid($"'{item.WidgetName}' is not available to you.");
            if (WebWidgetPlacementAccess.IsPlacementInstance(_widgets, item.InstanceId))
                return Invalid($"Instance id '{item.InstanceId}' belongs to a widget placement.");
            if (!WebDashboardLayouts.IsValidZone(item.Zone))
                return Invalid($"Zone '{item.Zone}' is not valid.");
            if (item.InstanceId.Length > 0 && !WebWidgetRegistry.IsValidInstanceId(item.InstanceId))
                return Invalid($"Instance id '{item.InstanceId}' is not valid.");
            if (item.Parameters.Count > MaxParameters || item.Parameters.Any(p => p.Key is null || p.Value is null || p.Key.Length > 100 || p.Value.Length > MaxParameterLength))
                return Invalid("Too many, too long or empty widget parameters.");
        }

        var stored = await FullLayoutAsync(owner.Value!, dashboardKey, cancellationToken).ConfigureAwait(false);
        var hidden = await HiddenAsync(security, stored.Items, cancellationToken).ConfigureAwait(false);
        if (hidden.Count > 0 && items.Any(i => i.InstanceId.Length > 0 && hidden.Any(h => string.Equals(h.InstanceId, i.InstanceId, StringComparison.Ordinal))))
            return Invalid("An instance id is already in use.");
        if (items.Count + hidden.Count > WebDashboardLayouts.MaxItems)
            return Invalid($"A dashboard holds at most {WebDashboardLayouts.MaxItems} items.");

        var layout = new WebDashboardLayout { OwnerKey = owner.Value!, DashboardKey = dashboardKey, Items = WebDashboardLayouts.MergeHidden(WebDashboardLayouts.Normalize(items), hidden) };
        var saved = await _store.SaveAsync(layout, expectedVersion, cancellationToken).ConfigureAwait(false);
        return saved.IsSuccess
            ? Result<WebDashboardLayout>.Success(await VisibleAsync(httpContext, saved.Value!, cancellationToken).ConfigureAwait(false))
            : saved;
    }

    /// <summary>
    /// Renders the caller's dashboard: a <c>[data-wl-dashboard]</c> element with one
    /// <c>[data-wl-dashboard-zone]</c> per zone (<paramref name="zones"/> first, in order) and the
    /// widgets inside. Empty when the caller has no dashboard.
    /// </summary>
    public async Task<string> RenderAsync(HttpContext httpContext, string dashboardKey, IReadOnlyList<string>? zones, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(httpContext);
        var result = await GetAsync(httpContext, dashboardKey, cancellationToken).ConfigureAwait(false);
        if (result.IsFailure)
            return string.Empty;
        var layout = result.Value!;
        var zoneNames = (zones ?? []).Concat(layout.Items.Select(i => i.Zone)).Distinct(StringComparer.OrdinalIgnoreCase).DefaultIfEmpty("main").ToList();
        var basePath = httpContext.Request.PathBase.Value ?? "";
        var security = WebSecurityContext.Get(httpContext);

        var html = new StringBuilder("<div").Append(_renderer.KitClass(k => k.DashboardClass)).Append(" data-wl-dashboard=\"").Append(A(dashboardKey))
            .Append("\" data-wl-dashboard-url=\"").Append(A(basePath + DashboardContributor.Prefix + Uri.EscapeDataString(dashboardKey)))
            .Append("\" data-wl-dashboard-version=\"").Append(layout.Version).Append("\">");
        foreach (var zone in zoneNames)
        {
            html.Append("<section").Append(_renderer.KitClass(k => k.DashboardZoneClass)).Append(" data-wl-dashboard-zone=\"").Append(A(zone)).Append("\">");
            foreach (var item in layout.Items.Where(i => string.Equals(i.Zone, zone, StringComparison.OrdinalIgnoreCase)))
            {
                // Layouts saved before a placement rule was added may still name the widget.
                if (_widgets.Find(item.WidgetName) is not { } widget || !await AllowsAsync(security, widget, cancellationToken).ConfigureAwait(false)
                    || WebWidgetPlacementAccess.IsPlacementInstance(_widgets, item.InstanceId))
                    continue;
                var attributes = "data-wl-dashboard-item=\"" + A(item.InstanceId) + "\" data-wl-dashboard-widget=\"" + A(item.WidgetName)
                    + "\" data-wl-dashboard-params=\"" + A(JsonSerializer.Serialize(item.Parameters, WebJson.Default)) + "\"";
                html.Append(await _renderer.RenderAsync(httpContext, item.WidgetName, item.InstanceId, item.Parameters, attributes, cancellationToken).ConfigureAwait(false));
            }
            html.Append("</section>");
        }
        return html.Append("</div>").ToString();
    }

    /// <summary>Widgets the caller may add to dashboards.</summary>
    public async Task<IReadOnlyList<Widgets.Models.WebWidgetDefinition>> AvailableWidgetsAsync(HttpContext httpContext, CancellationToken cancellationToken)
    {
        var security = WebSecurityContext.Get(httpContext);
        var available = new List<Widgets.Models.WebWidgetDefinition>();
        foreach (var widget in _widgets.Widgets.Where(w => w.Dashboard).OrderBy(w => w.Name, StringComparer.Ordinal))
        {
            if (await AllowsAsync(security, widget, cancellationToken).ConfigureAwait(false))
                available.Add(widget);
        }
        return available;
    }

    /// <summary>The stored layout, or the defaults (with stable ids) when nothing was saved yet.</summary>
    private async Task<WebDashboardLayout> FullLayoutAsync(string owner, string dashboardKey, CancellationToken cancellationToken)
    {
        var stored = await _store.GetAsync(owner, dashboardKey, cancellationToken).ConfigureAwait(false);
        return stored ?? new WebDashboardLayout
        {
            OwnerKey = owner,
            DashboardKey = dashboardKey,
            // Defaults get stable ids, so widget settings saved before the first layout save still match.
            Items = WebDashboardLayouts.Normalize((await _defaults.GetAsync(dashboardKey, cancellationToken).ConfigureAwait(false))
                .Select((item, position) => string.IsNullOrEmpty(item.InstanceId)
                    ? item with { InstanceId = WebDashboardLayouts.DefaultInstanceId(owner, dashboardKey, position, item.WidgetName) }
                    : item))
        };
    }

    /// <summary>The layout with only the items the caller may see.</summary>
    private async Task<WebDashboardLayout> VisibleAsync(HttpContext httpContext, WebDashboardLayout layout, CancellationToken cancellationToken)
    {
        var security = WebSecurityContext.Get(httpContext);
        var visible = new List<WebDashboardItem>(layout.Items.Count);
        foreach (var item in layout.Items)
        {
            if (await IsVisibleAsync(security, item, cancellationToken).ConfigureAwait(false))
                visible.Add(item);
        }
        return visible.Count == layout.Items.Count ? layout : layout with { Items = visible };
    }

    /// <summary>
    /// Stored items the caller does not get to see but that a save keeps: widgets it may not use and
    /// widgets that are not registered now (a plugin that is not loaded). Items that reuse a
    /// placement's instance id are invalid, so they are neither shown nor kept.
    /// </summary>
    private async Task<IReadOnlyList<WebDashboardItem>> HiddenAsync(WebSecurityContext? security, IReadOnlyList<WebDashboardItem> items, CancellationToken cancellationToken)
    {
        var hidden = new List<WebDashboardItem>();
        foreach (var item in items)
        {
            if (!WebWidgetPlacementAccess.IsPlacementInstance(_widgets, item.InstanceId) && !await IsVisibleAsync(security, item, cancellationToken).ConfigureAwait(false))
                hidden.Add(item);
        }
        return hidden;
    }

    private async ValueTask<bool> IsVisibleAsync(WebSecurityContext? security, WebDashboardItem item, CancellationToken cancellationToken) =>
        _widgets.Find(item.WidgetName) is { } widget && await AllowsAsync(security, widget, cancellationToken).ConfigureAwait(false)
        && !WebWidgetPlacementAccess.IsPlacementInstance(_widgets, item.InstanceId);

    private async Task<Result<string>> OwnerAsync(HttpContext httpContext, string dashboardKey, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(httpContext);
        if (!WebDashboardLayouts.IsValidKey(dashboardKey))
            return Result<string>.Failure(Error.Validation(WebDashboardErrors.InvalidKeyCode, "The dashboard key is not valid."));
        var owner = await _owners.ResolveAsync(httpContext, dashboardKey, cancellationToken).ConfigureAwait(false);
        if (owner is null)
            return Result<string>.Failure(Error.Unauthorized(WebDashboardErrors.NoOwnerCode, "Sign in to use this dashboard."));
        if (!WebDashboardLayouts.IsValidKey(owner))
            throw new InvalidOperationException("IWebDashboardOwnerResolver returned an invalid owner key.");
        return Result<string>.Success(owner);
    }

    private async ValueTask<bool> AllowsAsync(WebSecurityContext? security, Widgets.Models.WebWidgetDefinition widget, CancellationToken cancellationToken) =>
        await _access.AllowsAsync(security, widget.Access, cancellationToken).ConfigureAwait(false)
        && await WebWidgetPlacementAccess.AllowsAsync(_widgets, _access, security, widget, cancellationToken).ConfigureAwait(false);

    private static Result<WebDashboardLayout> Invalid(string message) =>
        Result<WebDashboardLayout>.Failure(Error.Validation(WebDashboardErrors.InvalidCode, message));

    private static string A(string value) => TemplateEncoder.Html.Encode(value);
}
