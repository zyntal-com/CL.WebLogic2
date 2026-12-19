using Microsoft.AspNetCore.Http;

namespace CL.WebLogic.Bots.Services;

/// <summary>
/// Verifies HTTP Message Signatures (RFC 9421, "Web Bot Auth") on requests that carry <c>Signature</c>,
/// <c>Signature-Input</c> and <c>Signature-Agent</c> headers. Register with <c>web.AddBotSignatureVerifier&lt;T&gt;()</c>;
/// a request a verifier accepts counts as the named crawler, verified, whatever its address.
/// </summary>
public interface IWebBotSignatureVerifier
{
    /// <summary>The catalog name of the crawler whose valid signature the request carries, or null.</summary>
    ValueTask<string?> VerifyAsync(HttpContext context, CancellationToken cancellationToken);
}
