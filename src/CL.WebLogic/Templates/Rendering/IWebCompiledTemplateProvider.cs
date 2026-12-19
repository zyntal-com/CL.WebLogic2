namespace CL.WebLogic.Templates.Rendering;

/// <summary>Supplies build-time compiled templates for an application.</summary>
/// <remarks>Implementations must match the normalized path and both source hashes. The theme
/// loader resolves the effective source before consulting providers.</remarks>
public interface IWebCompiledTemplateProvider
{
    /// <summary>Application-defined identity of the theme compiled into this provider.</summary>
    string ThemeId { get; }

    /// <summary>Version of the generated template execution contract.</summary>
    int FormatVersion { get; }

    /// <summary>Returns a compiled template matching the path and both source hashes, or null.</summary>
    CompiledTemplate? Find(string normalizedPath, string sourceHash, string exactSourceHash);
}
