namespace CL.WebLogic.Forms.Signatures;

/// <summary>How somebody signed.</summary>
public enum WebSignatureKind
{
    /// <summary>With a mouse, finger or pen: the value is SVG path data.</summary>
    Drawn,

    /// <summary>By typing a name: the value is the name.</summary>
    Typed
}
