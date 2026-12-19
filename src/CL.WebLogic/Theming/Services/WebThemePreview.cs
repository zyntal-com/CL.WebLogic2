using CL.WebLogic.Configuration.Services;
using CL.WebLogic.Security.Sessions;
using CL.WebLogic.Templates.Rendering;
using Microsoft.AspNetCore.Http;

namespace CL.WebLogic.Theming.Services;

/// <summary>
/// Theme preview for administrators: <see cref="Start"/> stores a theme name in the signed-in user's session, and
/// while it is set (and the user still holds <c>Theme.PreviewPermission</c>) their pages use that theme. The preview
/// lives in the session, so it ends at sign-out. Previewed responses are personal, so no shared cache stores them.
/// </summary>
public sealed class WebThemePreview : IWebThemeSelector
{
    /// <summary>The session key holding the previewed theme.</summary>
    public const string SessionKey = "weblogic.theme.preview";

    private readonly WebLogicConfigHolder _config;
    private readonly ITemplateAuthorizer _authorizer;

    /// <summary>Creates the selector.</summary>
    public WebThemePreview(WebLogicConfigHolder config, ITemplateAuthorizer authorizer)
    {
        _config = config ?? throw new ArgumentNullException(nameof(config));
        _authorizer = authorizer ?? throw new ArgumentNullException(nameof(authorizer));
    }

    /// <inheritdoc/>
    public string? SelectTheme(HttpContext context)
    {
        ArgumentNullException.ThrowIfNull(context);
        // Only signed-in users with the permission: reading an anonymous visitor's session would make cacheable pages personal.
        if (context.User.Identity?.IsAuthenticated != true || !_authorizer.HasPermission(context, _config.Current.Theme.PreviewPermission))
            return null;
        return context.Features.Get<IWebSession>()?.GetString(SessionKey);
    }

    /// <summary>Starts previewing <paramref name="theme"/> (a folder next to the configured theme) for the caller.</summary>
    /// <returns>False when the caller may not preview or the name is not a theme folder name.</returns>
    public bool Start(HttpContext context, string theme)
    {
        ArgumentNullException.ThrowIfNull(context);
        if (context.User.Identity?.IsAuthenticated != true || !_authorizer.HasPermission(context, _config.Current.Theme.PreviewPermission)
            || !WebThemeManifestReader.IsFolderName(theme ?? string.Empty) || context.Features.Get<IWebSession>() is not { } session)
            return false;
        session.SetString(SessionKey, theme!);
        return true;
    }

    /// <summary>Ends the caller's preview.</summary>
    [System.Diagnostics.CodeAnalysis.SuppressMessage("Performance", "CA1822", Justification = "Part of the injected service's API, next to Start.")]
    public void Stop(HttpContext context)
    {
        ArgumentNullException.ThrowIfNull(context);
        context.Features.Get<IWebSession>()?.Remove(SessionKey);
    }
}
