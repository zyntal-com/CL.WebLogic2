namespace CL.WebLogic.Realtime.Services;

/// <summary>The <c>Error.Code</c> values of reading and pushing messages.</summary>
public static class WebMessageErrorCodes
{
    /// <summary>The message is empty, too long or not readable (a validation error).</summary>
    public const string Invalid = "weblogic.message.invalid";

    /// <summary>Nobody is signed in (unauthorized).</summary>
    public const string SignInRequired = "weblogic.message.sign_in";

    /// <summary>
    /// The sender does not take part in the conversation, or there is none (not found). The same answer for both, so
    /// nobody learns which conversations exist.
    /// </summary>
    public const string NoConversation = "weblogic.message.no_conversation";
}
