using CL.WebLogic.Templates.Ast;

namespace CL.WebLogic.Templates.Rendering;

/// <summary>A template with its <c>{extends}</c> chain resolved, ready to compile.</summary>
/// <param name="Document">The merged document (no <c>{extends}</c>, no <c>{parent}</c>).</param>
/// <param name="SourceHash">Hash over the sources of the whole chain (<c>TemplateSourceHash.Compute</c>).</param>
/// <param name="ExactHash">Exact hash over the sources of the whole chain (<c>TemplateSourceHash.ComputeExact</c>).</param>
/// <param name="Paths">The template's path, then each template it extends, nearest first.</param>
public sealed record ResolvedTemplateSource(TemplateDocument Document, string SourceHash, string ExactHash, IReadOnlyList<string> Paths);
