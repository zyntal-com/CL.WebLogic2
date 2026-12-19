namespace CL.WebLogic.Templates.Ast;

/// <summary>
/// <c>{block:name}…{/block}</c>: a named, replaceable part of a template. A template that <c>{extends}</c> this one
/// can replace it; otherwise its body renders where it stands.
/// </summary>
public sealed class BlockNode : TemplateNode
{
    /// <summary>Creates the block.</summary>
    public BlockNode(string name, IReadOnlyList<TemplateNode> body)
    {
        Name = name;
        Body = body;
    }

    /// <summary>The block name.</summary>
    public string Name { get; }

    /// <summary>The block content.</summary>
    public IReadOnlyList<TemplateNode> Body { get; }
}
