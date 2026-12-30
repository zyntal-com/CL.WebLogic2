namespace CL.WebLogic.Forms.Signatures;

/// <summary>What <see cref="WebSignatureReader"/> accepts.</summary>
public sealed record WebSignatureRules
{
    /// <summary>Accept a typed name instead of a drawing (the way to sign with a keyboard or a screen reader).</summary>
    public bool AllowTyped { get; init; } = true;

    /// <summary>Longest path data of a drawing, in characters (the kit stops at the field's <c>maxlength</c>, else 20000).</summary>
    public int MaxPathLength { get; init; } = 20_000;

    /// <summary>Shortest line that counts as a signature, over all strokes, in the units of the 600 × 240 box: a dot is not one.</summary>
    public int MinStrokeLength { get; init; } = 40;

    /// <summary>Longest typed name.</summary>
    public int MaxNameLength { get; init; } = 200;

    /// <summary>Refuse a signature that comes without its picture.</summary>
    public bool RequirePicture { get; init; }

    /// <summary>Largest picture in bytes.</summary>
    public int MaxPictureBytes { get; init; } = 200_000;
}
