using CL.WebLogic.Templates.Rendering;
using Microsoft.AspNetCore.Http;

namespace CL.WebLogic.Theming.Services;

/// <summary>Makes the request's theme settings available to templates (<c>{theme:name}</c>, <c>{theme_css}</c>).</summary>
public sealed class ThemeSettingsGlobalsProvider : ITemplateGlobalsProvider
{
    /// <summary>The global holding the settings (read by the <c>theme</c> scope).</summary>
    public const string SettingsKey = "theme";

    /// <summary>The global holding the CSS of <c>{theme_css}</c>; the dot keeps it out of reach of template paths.</summary>
    public const string CssKey = "weblogic.theme_css";

    private readonly WebActiveTheme _theme;
    private readonly WebThemeSettings _settings;

    /// <summary>Creates the provider.</summary>
    public ThemeSettingsGlobalsProvider(WebActiveTheme theme, WebThemeSettings settings)
    {
        _theme = theme ?? throw new ArgumentNullException(nameof(theme));
        _settings = settings ?? throw new ArgumentNullException(nameof(settings));
    }

    /// <inheritdoc/>
    public void Contribute(IDictionary<string, object?> globals, HttpContext? httpContext)
    {
        ArgumentNullException.ThrowIfNull(globals);
        var snapshot = _settings.For(_theme.For(httpContext));
        globals[SettingsKey] = snapshot.Values;
        globals[CssKey] = snapshot.Css;
    }
}
