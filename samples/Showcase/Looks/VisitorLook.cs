namespace Showcase.Looks;

/// <summary>
/// What one visitor chose, kept in three cookies. The server writes it into the page, so the first paint is right
/// and it works without JavaScript. Cookies come from outside: only names the site knows are used.
/// </summary>
public static class VisitorLook
{
    private const string ThemeCookie = "look_theme";
    private const string SchemeCookie = "look_scheme";
    private const string SizeCookie = "look_size";

    /// <summary>The visitor's theme.</summary>
    public static LookTheme Theme(HttpContext? http) =>
        LookCatalog.Find(http?.Request.Cookies[ThemeCookie]) ?? LookCatalog.Find(LookCatalog.DefaultTheme)!;

    /// <summary>The visitor's light, dark or auto.</summary>
    public static string Scheme(HttpContext? http) =>
        http?.Request.Cookies[SchemeCookie] is { } value && LookCatalog.Schemes.Contains(value) ? value : LookCatalog.DefaultScheme;

    /// <summary>The visitor's size, from xs to xl.</summary>
    public static string Size(HttpContext? http) =>
        http?.Request.Cookies[SizeCookie] is { } value && IsSize(value) ? value : LookCatalog.DefaultSize;

    /// <summary>Remembers a choice; false when a name is unknown.</summary>
    public static bool Choose(HttpContext http, string? theme, string? scheme, string? size)
    {
        ArgumentNullException.ThrowIfNull(http);
        if ((theme is not null && LookCatalog.Find(theme) is null) || (scheme is not null && !LookCatalog.Schemes.Contains(scheme)) || (size is not null && !IsSize(size)))
            return false;
        var options = new CookieOptions { MaxAge = TimeSpan.FromDays(365), HttpOnly = true, IsEssential = true, SameSite = SameSiteMode.Lax, Secure = http.Request.IsHttps };
        if (theme is not null)
            http.Response.Cookies.Append(ThemeCookie, theme, options);
        if (scheme is not null)
            http.Response.Cookies.Append(SchemeCookie, scheme, options);
        if (size is not null)
            http.Response.Cookies.Append(SizeCookie, size, options);
        return true;
    }

    private static bool IsSize(string value) => LookCatalog.Sizes.Any(s => s.Name == value);
}
