using System.Text.Json.Nodes;

namespace CL.WebLogic.Identity.Services;

/// <summary>A token endpoint answer: the response, or an OAuth error.</summary>
internal sealed record WebOidcTokenResult(JsonObject? Response, string? Error, string? Description)
{
    public static WebOidcTokenResult Ok(JsonObject response) => new(response, null, null);

    public static WebOidcTokenResult Fail(string error, string description) => new(null, error, description);
}
