using Microsoft.AspNetCore.Http;

namespace CL.WebLogic.Theming.Services;

/// <summary>
/// Picks the theme for a request: per tenant, per host, or a preview. Selectors run in registration order; the
/// first that returns a name wins, and with none the configured theme is used.
/// </summary>
public interface IWebThemeSelector
{
    /// <summary>
    /// The folder name of a theme next to the configured one (<c>"shop-dark"</c>), or null to leave the choice to the
    /// next selector. Names that are not plain folder names, or folders that do not exist, are ignored.
    /// </summary>
    string? SelectTheme(HttpContext context);
}
