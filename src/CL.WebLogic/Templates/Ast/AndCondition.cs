namespace CL.WebLogic.Templates.Ast;

/// <summary>Every condition must hold (<c>{if:auth and model:stock gt 0}</c>).</summary>
public sealed class AndCondition : TemplateCondition
{
    /// <summary>Creates the condition.</summary>
    public AndCondition(IReadOnlyList<TemplateCondition> conditions) => Conditions = conditions;

    /// <summary>The conditions, tested in order until one fails.</summary>
    public IReadOnlyList<TemplateCondition> Conditions { get; }
}
