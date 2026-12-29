using CL.WebLogic.Configuration.Services;
using CL.WebLogic.Results;
using CL.WebLogic.Routing;
using CL.WebLogic.Routing.Models;
using CL.WebLogic.Routing.Services;
using Microsoft.AspNetCore.Http;

namespace CL.WebLogic.Theming.Services;

/// <summary>
/// Theme preview endpoints for administrators (<c>Theme.PreviewPermission</c>):
/// <c>GET /_weblogic/theme/preview</c> lists the themes next to the configured one and the current preview,
/// <c>POST</c> with <c>{"theme":"name"}</c> starts previewing it, <c>DELETE</c> ends the preview.
/// </summary>
public sealed class ThemePreviewContributor : IWebContributor
{
    /// <summary>Contributor id.</summary>
    public const string ContributorId = "weblogic.theme";

    private readonly WebThemePreview _preview;
    private readonly WebActiveTheme _theme;
    private readonly WebLogicConfigHolder _config;

    /// <summary>Creates the contributor.</summary>
    public ThemePreviewContributor(WebThemePreview preview, WebActiveTheme theme, WebLogicConfigHolder config)
    {
        _preview = preview ?? throw new ArgumentNullException(nameof(preview));
        _theme = theme ?? throw new ArgumentNullException(nameof(theme));
        _config = config ?? throw new ArgumentNullException(nameof(config));
    }

    /// <summary>Descriptor.</summary>
    public static WebContributorDescriptor Descriptor { get; } = new()
    {
        Id = ContributorId,
        Name = "WebLogic theme preview",
        Kind = "System",
        Description = "Lets administrators preview another theme in their own session."
    };

    private sealed record PreviewRequest(string? Theme);

    // A theme with a parent, or with pages of its own. A folder with only assets (the parent theme a UI kit ships its
    // files in) has no templates to show: previewing it would break every page of that session.
    private bool CanPreview(string folder)
    {
        if (!File.Exists(Path.Combine(folder, WebThemeManifestReader.FileName)))
            return false;
        try
        {
            if (WebThemeManifestReader.Read(folder).Parent is not null)
                return true;
            var assets = Path.Combine(folder, _config.Current.Theme.AssetsFolder) + Path.DirectorySeparatorChar;
            return Directory.EnumerateFiles(folder, "*.html", SearchOption.AllDirectories)
                .Any(file => !file.StartsWith(assets, ThemePaths.Comparison));
        }
        catch (Exception ex) when (ex is InvalidDataException or IOException or UnauthorizedAccessException)
        {
            return false;
        }
    }

    /// <inheritdoc/>
    public Task ContributeAsync(WebContributionBuilder builder, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(builder);
        var group = builder.MapGroup("/_weblogic/theme").RequirePermissions(_config.Current.Theme.PreviewPermission).ExcludeFromOpenApi();

        group.MapApi("/preview", (request, _) =>
        {
            var configured = _theme.Configured.RootPath;
            var parent = Path.GetDirectoryName(configured) ?? configured;
            var themes = Directory.Exists(parent)
                ? Directory.EnumerateDirectories(parent).Select(Path.GetFileName).OfType<string>()
                    .Where(name => WebThemeManifestReader.IsFolderName(name) && CanPreview(Path.Combine(parent, name)))
                    .Order(StringComparer.OrdinalIgnoreCase).ToList()
                : [];
            return ValueTask.FromResult<WebResult>(WebResult.Json(new
            {
                configured = Path.GetFileName(configured),
                current = Path.GetFileName(_theme.For(request.HttpContext).RootPath),
                preview = _preview.SelectTheme(request.HttpContext),
                themes
            }));
        }).WithName("weblogic.theme.preview").WithDescription("Themes and the current preview");

        group.MapApi("/preview", async (request, ct) =>
        {
            var body = await request.ReadJsonAsync<PreviewRequest>(ct).ConfigureAwait(false);
            var configured = _theme.Configured.RootPath;
            if (body?.Theme is not { } name || ThemeLinks.SiblingTheme(configured, name) is not { } folder || !CanPreview(folder))
                return WebResult.Problem(StatusCodes.Status400BadRequest, "Unknown theme");
            return _preview.Start(request.HttpContext, name) ? WebResult.NoContent() : WebResult.Problem(StatusCodes.Status403Forbidden);
        }, "POST").WithName("weblogic.theme.preview.start").WithDescription("Start previewing a theme");

        group.MapApi("/preview", (request, _) =>
        {
            _preview.Stop(request.HttpContext);
            return ValueTask.FromResult<WebResult>(WebResult.NoContent());
        }, "DELETE").WithName("weblogic.theme.preview.stop").WithDescription("Stop the preview");
        return Task.CompletedTask;
    }
}
