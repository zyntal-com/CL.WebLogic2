namespace CL.WebLogic.Routing.Models;

/// <summary>A documented query or header parameter of an API route (OpenAPI). Route values are documented from the pattern.</summary>
/// <param name="Name">The parameter name.</param>
/// <param name="In"><c>query</c> or <c>header</c>.</param>
/// <param name="Type">The value's .NET type.</param>
/// <param name="Required">Whether callers must send it.</param>
/// <param name="Description">What it does, or null.</param>
public sealed record WebApiParameter(string Name, string In, Type Type, bool Required = false, string? Description = null);
