namespace CL.WebLogic.Forms.Models;

/// <summary>Upload limits of a file field.</summary>
public sealed record WebFileRules
{
    /// <summary>Maximum bytes per file (null = <c>Forms.MaxFileBytes</c>).</summary>
    public long? MaxBytes { get; init; }

    /// <summary>Allowed extensions (empty = <c>Forms.AllowedExtensions</c>).</summary>
    public IReadOnlyList<string> Extensions { get; init; } = [];

    /// <summary>Maximum number of files (multiple uploads).</summary>
    public int MaxFiles { get; init; } = 1;

    /// <summary>Maximum bytes of all files of the field together (null = no limit beyond the body limit).</summary>
    public long? MaxTotalBytes { get; init; }

    /// <summary>The client may send files in parts before the form (see <c>WebFileAttribute.InParts</c>).</summary>
    public bool InParts { get; init; }

    /// <summary>Only images (PNG, JPEG, GIF, WebP, BMP — checked by content).</summary>
    public bool ImagesOnly { get; init; }

    /// <summary>Maximum image width.</summary>
    public int? MaxWidth { get; init; }

    /// <summary>Maximum image height.</summary>
    public int? MaxHeight { get; init; }
}
