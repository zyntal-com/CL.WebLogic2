namespace CL.WebLogic.Templates.Rendering;

/// <summary>A template's source and the layer it came from (0 = the selected theme, then each parent theme, then plugins).</summary>
/// <param name="Source">The template text.</param>
/// <param name="Layer">Where it was found; <c>{extends:parent}</c> looks for the same path below this layer.</param>
public sealed record TemplateSourceFile(string Source, int Layer);
