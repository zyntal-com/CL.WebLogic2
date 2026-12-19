namespace CL.WebLogic.Templates.Ast;

/// <summary>
/// <c>{parent}</c> inside a replacing block: the content of the block it replaces. Resolved when the template is
/// loaded (see <c>TemplateInheritance</c>), so engines never render it.
/// </summary>
public sealed class ParentNode : TemplateNode
{
    /// <summary>The single instance.</summary>
    public static readonly ParentNode Instance = new();

    private ParentNode()
    {
    }
}
