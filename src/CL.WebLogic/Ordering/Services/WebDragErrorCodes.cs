namespace CL.WebLogic.Ordering.Services;

/// <summary>The <c>Error.Code</c> values of <see cref="WebDragOrder"/>.</summary>
public static class WebDragErrorCodes
{
    /// <summary>
    /// The move does not fit what is stored or what the user may change (a conflict). One code and message for both, so
    /// nobody learns which ids exist.
    /// </summary>
    public const string Changed = "weblogic.drag.changed";

    /// <summary>The drop was on a zone, which has no order (a validation error).</summary>
    public const string Zone = "weblogic.drag.zone";
}
