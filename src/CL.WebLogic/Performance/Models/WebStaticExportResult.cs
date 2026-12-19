namespace CL.WebLogic.Performance.Models;

/// <summary>What <c>WebStaticExporter.ExportAsync</c> wrote and what it refused.</summary>
public sealed class WebStaticExportResult
{
    /// <summary>Pages written (site paths).</summary>
    public List<string> Pages { get; } = [];

    /// <summary>Assets written (site paths, without query strings).</summary>
    public List<string> Assets { get; } = [];

    /// <summary>Paths not exported, with the reason (personal or uncacheable responses, errors, unsafe paths).</summary>
    public Dictionary<string, string> Skipped { get; } = new(StringComparer.Ordinal);
}
