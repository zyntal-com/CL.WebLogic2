namespace CL.WebLogic.Theming.Services;

/// <summary>
/// A cache of something read from the theme's files (templates, asset fingerprints, texts, <c>theme.json</c>).
/// <see cref="ThemeSyncService"/> invalidates every one after a sync, so new files show at once even when
/// <c>Theme.TemplateChangeCheckSeconds</c> is 0 (never re-check). Register an app cache with
/// <c>services.AddSingleton&lt;IWebThemeCache&gt;(...)</c>; the built-in <see cref="Templates.Rendering.ITemplateAssetUrlResolver"/> and
/// <see cref="Localization.Services.IWebTextResources"/> are included when they implement it.
/// </summary>
public interface IWebThemeCache
{
    /// <summary>Drops everything cached, so the next use reads the theme's files again.</summary>
    void Invalidate();
}
