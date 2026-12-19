namespace CL.WebLogic.Templates.Rendering;

/// <summary>Version of the contract shared with build-time compiled templates.</summary>
public static class WebCompiledTemplateFormat
{
    /// <summary>Current supported format version.</summary>
    /// <remarks>Increment when parser output or generated execution semantics become incompatible.
    /// The build tool compiles this same source file to stamp generated providers.</remarks>
    public const int CurrentVersion = 1;
}
