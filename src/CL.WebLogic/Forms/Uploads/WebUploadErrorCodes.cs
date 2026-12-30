namespace CL.WebLogic.Forms.Uploads;

/// <summary>The <c>Error.Code</c> values of <see cref="WebUploadChecker.CheckAsync"/>. All are validation errors.</summary>
public static class WebUploadErrorCodes
{
    /// <summary>The request holds no file under the name, or only empty ones.</summary>
    public const string Missing = "weblogic.upload.missing";

    /// <summary>More files than the rules allow, or more bytes together.</summary>
    public const string TooMany = "weblogic.upload.too_many";

    /// <summary>A file has a size, type or content the rules do not allow.</summary>
    public const string Refused = "weblogic.upload.refused";

    /// <summary>The body is not a readable form.</summary>
    public const string Unreadable = "weblogic.upload.unreadable";
}
