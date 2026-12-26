namespace Showcase.Layouts;

/// <summary>What is kept: the saved layout of each page.</summary>
public sealed class LayoutState
{
    /// <summary>The layouts by page name.</summary>
    public Dictionary<string, PageLayout> Pages { get; set; } = [];
}
