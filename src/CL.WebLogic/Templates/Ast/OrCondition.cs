namespace CL.WebLogic.Templates.Ast;

/// <summary>At least one condition must hold (<c>{if:group:admin or permission:posts.edit}</c>).</summary>
public sealed class OrCondition : TemplateCondition
{
    /// <summary>Creates the condition.</summary>
    public OrCondition(IReadOnlyList<TemplateCondition> conditions) => Conditions = conditions;

    /// <summary>The conditions, tested in order until one holds.</summary>
    public IReadOnlyList<TemplateCondition> Conditions { get; }
}
