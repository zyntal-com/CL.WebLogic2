namespace CL.WebLogic.Theming.Models;

/// <summary>What a theme setting holds. Every type has a strict format, so a value can be written into CSS safely.</summary>
public enum WebThemeSettingType
{
    /// <summary>A hex colour (<c>#rgb</c>, <c>#rrggbb</c>, <c>#rrggbbaa</c>).</summary>
    Color,

    /// <summary>A CSS length (<c>0</c>, <c>12px</c>, <c>1.5rem</c>, <c>80%</c>…).</summary>
    Length,

    /// <summary>A number.</summary>
    Number,

    /// <summary>A font stack of names and generic families (<c>Inter, system-ui, sans-serif</c>).</summary>
    Font,

    /// <summary>An https URL or a site-relative path (<c>/assets/logo.svg</c>).</summary>
    Url,

    /// <summary>Short text, for templates only (never written into CSS).</summary>
    Text,

    /// <summary><c>true</c> or <c>false</c>.</summary>
    Boolean,

    /// <summary>One of the setting's <c>choices</c>.</summary>
    Choice
}
