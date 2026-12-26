namespace CL.WebLogic.Forms.Attributes;

/// <summary>Upload rules of a file field.</summary>
[AttributeUsage(AttributeTargets.Property, Inherited = true)]
public sealed class WebFileAttribute : Attribute
{
    /// <summary>Maximum bytes per file (0 = <c>Forms.MaxFileBytes</c>).</summary>
    public long MaxBytes { get; set; }

    /// <summary>Allowed extensions, comma separated (e.g. <c>.png,.jpg</c>).</summary>
    public string? Extensions { get; set; }

    /// <summary>Maximum number of files.</summary>
    public int MaxFiles { get; set; } = 1;

    /// <summary>Maximum bytes of all files of the field together (0 = no limit beyond the request's body limit).</summary>
    public long MaxTotalBytes { get; set; }

    /// <summary>
    /// Let the client send large files in parts before the form is sent: progress, pausing, and going on after a lost
    /// connection. The upload addresses do not know the page's access rules: anyone who knows the form's id can leave a file
    /// waiting on the server (within <c>Forms.PartUploadMaxWaitingBytes</c>), so it is off unless a field asks for it. All
    /// other rules stay the same.
    /// </summary>
    public bool InParts { get; set; }

    /// <summary>Only images (checked by content).</summary>
    public bool ImagesOnly { get; set; }

    /// <summary>Maximum image width (0 = any).</summary>
    public int MaxWidth { get; set; }

    /// <summary>Maximum image height (0 = any).</summary>
    public int MaxHeight { get; set; }
}
