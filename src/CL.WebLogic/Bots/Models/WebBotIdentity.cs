namespace CL.WebLogic.Bots.Models;

/// <summary>The crawler a request claims to be, and whether that was verified (<c>WebSecurityContext.Bot</c>).</summary>
/// <param name="Bot">The catalog entry its User-Agent matched.</param>
/// <param name="Verification">The verification result.</param>
public sealed record WebBotIdentity(WebBotDefinition Bot, WebBotVerification Verification)
{
    /// <summary>True when the request is from the crawler it names.</summary>
    public bool IsVerified => Verification == WebBotVerification.Verified;
}
