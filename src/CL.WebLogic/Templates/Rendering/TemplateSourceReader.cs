namespace CL.WebLogic.Templates.Rendering;

/// <summary>Reads the template at <paramref name="path"/> from the first layer at or after <paramref name="minimumLayer"/>; null when none has it.</summary>
/// <param name="path">Normalized template path.</param>
/// <param name="minimumLayer">The first layer to look in.</param>
/// <param name="cancellationToken">Cancels the read.</param>
public delegate ValueTask<TemplateSourceFile?> TemplateSourceReader(string path, int minimumLayer, CancellationToken cancellationToken);
