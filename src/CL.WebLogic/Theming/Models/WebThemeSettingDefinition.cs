namespace CL.WebLogic.Theming.Models;

/// <summary>A setting a theme declares in its <c>theme.json</c> (<c>"settings": { "primaryColor": { "type": "color", "default": "#0d6efd" } }</c>).</summary>
public sealed record WebThemeSettingDefinition
{
    /// <summary>The value type.</summary>
    public WebThemeSettingType Type { get; init; }

    /// <summary>The value used when the site sets none (must itself be valid).</summary>
    public string Default { get; init; } = string.Empty;

    /// <summary>Label for the admin UI, or null for the name.</summary>
    public string? Label { get; init; }

    /// <summary>The allowed values of a <see cref="WebThemeSettingType.Choice"/> setting.</summary>
    public IReadOnlyList<string> Choices { get; init; } = [];

    /// <summary>Whether <c>{theme_css}</c> writes it as a CSS custom property (colors, lengths, numbers, fonts, choices).</summary>
    public bool IsCss => Type is not (WebThemeSettingType.Text or WebThemeSettingType.Boolean or WebThemeSettingType.Url);
}
