namespace CL.WebLogic.Templates.Ast;

/// <summary>
/// A parsed template: an optional layout, the body nodes (with <c>{section}</c> blocks removed)
/// and the named sections the layout pulls in with <c>{rendersection}</c>.
/// </summary>
public sealed class TemplateDocument
{
    /// <summary>Creates the document.</summary>
    public TemplateDocument(string? layoutPath, IReadOnlyList<TemplateNode> nodes, IReadOnlyList<SectionDefinition> sections)
        : this(layoutPath, nodes, sections, null)
    {
    }

    /// <summary>Creates the document of a template that extends another.</summary>
    public TemplateDocument(string? layoutPath, IReadOnlyList<TemplateNode> nodes, IReadOnlyList<SectionDefinition> sections, string? extendsPath)
    {
        LayoutPath = layoutPath;
        Nodes = nodes;
        Sections = sections;
        ExtendsPath = extendsPath;
    }

    /// <summary>
    /// The template this one extends (<c>{extends:…}</c>), or null. Until it is resolved (<c>TemplateInheritance</c>),
    /// <see cref="Nodes"/> holds only the replacing blocks.
    /// </summary>
    public string? ExtendsPath { get; }

    /// <summary>Layout path from a leading <c>{layout:…}</c>, or null.</summary>
    public string? LayoutPath { get; }

    /// <summary>Body nodes.</summary>
    public IReadOnlyList<TemplateNode> Nodes { get; }

    /// <summary>Named sections for the layout.</summary>
    public IReadOnlyList<SectionDefinition> Sections { get; }
}
