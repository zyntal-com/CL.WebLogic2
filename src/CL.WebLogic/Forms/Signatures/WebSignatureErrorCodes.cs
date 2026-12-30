namespace CL.WebLogic.Forms.Signatures;

/// <summary>The <c>Error.Code</c> values of <see cref="WebSignatureReader"/>. All are validation errors.</summary>
public static class WebSignatureErrorCodes
{
    /// <summary>Nothing was signed.</summary>
    public const string Missing = "weblogic.signature.missing";

    /// <summary>What was sent is not a signature the rules accept.</summary>
    public const string Invalid = "weblogic.signature.invalid";

    /// <summary>The picture is missing though required, too large, or not a 600 × 240 PNG.</summary>
    public const string Picture = "weblogic.signature.picture";
}
