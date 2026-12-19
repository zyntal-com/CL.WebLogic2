namespace CL.WebLogic.Theming.Models;

/// <summary>The settings of one theme with the site's values applied.</summary>
/// <param name="Values">Every declared setting's value (booleans as <see cref="bool"/>, the rest as strings).</param>
/// <param name="Css">The CSS custom properties <c>{theme_css}</c> writes (<c>:root{--theme-primary-color:#0d6efd}</c>), or empty.</param>
/// <param name="Refused">Settings whose configured value was invalid (or undeclared) and was ignored.</param>
public sealed record WebThemeSettingsSnapshot(IReadOnlyDictionary<string, object?> Values, string Css, IReadOnlyList<string> Refused);
