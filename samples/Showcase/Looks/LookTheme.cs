namespace Showcase.Looks;

/// <summary>One of the kit's themes. The site shows them; the kit only knows the name.</summary>
/// <param name="Name">The value of <c>data-wui-theme</c>.</param>
/// <param name="About">What it looks like.</param>
/// <param name="GoodFor">Where it fits.</param>
public sealed record LookTheme(string Name, string About, string GoodFor)
{
    /// <summary>The name with a capital letter.</summary>
    public string Title => char.ToUpperInvariant(Name[0]) + Name[1..];
}
