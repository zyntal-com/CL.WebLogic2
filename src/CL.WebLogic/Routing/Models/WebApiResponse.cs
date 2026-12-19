namespace CL.WebLogic.Routing.Models;

/// <summary>A documented response of an API route (OpenAPI).</summary>
/// <param name="StatusCode">The HTTP status.</param>
/// <param name="Type">The body's .NET type, or null for no body.</param>
/// <param name="ContentType">The body's media type.</param>
/// <param name="Description">What the response means, or null for the status text.</param>
public sealed record WebApiResponse(int StatusCode, Type? Type, string ContentType = "application/json", string? Description = null);
