using CL.WebLogic.Routing.Models;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc;

namespace CL.WebLogic.Routing.Services;

/// <summary>
/// OpenAPI documentation and versioning for API routes and groups: what a route accepts and returns,
/// its extra parameters, its API version and its deprecation.
/// </summary>
public static class WebApiRouteExtensions
{
    /// <summary>The media type of problem responses.</summary>
    public const string ProblemContentType = "application/problem+json";

    /// <summary>
    /// A group for one API version: routes under <c>{prefix}/{version}</c> (<c>/api/v1</c>), listed under
    /// that version in the OpenAPI document (<c>/_weblogic/openapi/v1.json</c>).
    /// </summary>
    public static WebRouteGroupBuilder MapApiVersion(this IWebRouteMapper mapper, string version, string prefix = "/api")
    {
        ArgumentNullException.ThrowIfNull(mapper);
        ArgumentException.ThrowIfNullOrWhiteSpace(version);
        if (!version.All(c => char.IsAsciiLetterOrDigit(c) || c is '.' or '-' or '_'))
            throw new ArgumentException("An API version may only contain letters, digits, '.', '-' and '_'.", nameof(version));
        var group = mapper.MapGroup(prefix.TrimEnd('/') + "/" + version);
        group.Settings.Api.Version = version;
        return group;
    }

    /// <summary>Documents the request body as <typeparamref name="TBody"/> (read it with <c>BindJsonAsync&lt;TBody&gt;</c>).</summary>
    public static WebRouteBuilder Accepts<TBody>(this WebRouteBuilder builder, string contentType = "application/json") =>
        SetRequest(builder, typeof(TBody), contentType);

    /// <summary>Documents the request body of every route in the group as <typeparamref name="TBody"/>.</summary>
    public static WebRouteGroupBuilder Accepts<TBody>(this WebRouteGroupBuilder builder, string contentType = "application/json") =>
        SetRequest(builder, typeof(TBody), contentType);

    /// <summary>Documents a response with a <typeparamref name="TResponse"/> body.</summary>
    public static WebRouteBuilder Produces<TResponse>(this WebRouteBuilder builder, int statusCode = StatusCodes.Status200OK, string contentType = "application/json", string? description = null) =>
        Add(builder, new WebApiResponse(statusCode, typeof(TResponse), contentType, description));

    /// <summary>Documents a response with a <typeparamref name="TResponse"/> body for every route in the group.</summary>
    public static WebRouteGroupBuilder Produces<TResponse>(this WebRouteGroupBuilder builder, int statusCode = StatusCodes.Status200OK, string contentType = "application/json", string? description = null) =>
        Add(builder, new WebApiResponse(statusCode, typeof(TResponse), contentType, description));

    /// <summary>Documents a response without a body (<c>204</c>, <c>404</c>…).</summary>
    public static T Produces<T>(this T builder, int statusCode, string? description = null) where T : IWebRouteSettingsBuilder =>
        Add(builder, new WebApiResponse(statusCode, null, "application/json", description));

    /// <summary>
    /// Documents problem responses (<c>application/problem+json</c>, as <c>WebResult.Problem</c> writes them);
    /// a <c>400</c> is documented as a validation problem with <c>errors</c>.
    /// </summary>
    public static T ProducesProblem<T>(this T builder, params int[] statusCodes) where T : IWebRouteSettingsBuilder
    {
        foreach (var status in statusCodes)
            Add(builder, new WebApiResponse(status, status == StatusCodes.Status400BadRequest ? typeof(HttpValidationProblemDetails) : typeof(ProblemDetails), ProblemContentType));
        return builder;
    }

    /// <summary>Documents a query string parameter (a string; see the overload with a type).</summary>
    public static T WithQueryParameter<T>(this T builder, string name, bool required = false, string? description = null) where T : IWebRouteSettingsBuilder =>
        AddParameter(builder, new WebApiParameter(name, "query", typeof(string), required, description));

    /// <summary>Documents a query string parameter of type <paramref name="type"/>.</summary>
    public static T WithQueryParameter<T>(this T builder, string name, Type type, bool required = false, string? description = null) where T : IWebRouteSettingsBuilder =>
        AddParameter(builder, new WebApiParameter(name, "query", type ?? throw new ArgumentNullException(nameof(type)), required, description));

    /// <summary>Documents a request header (a string).</summary>
    public static T WithHeaderParameter<T>(this T builder, string name, bool required = false, string? description = null) where T : IWebRouteSettingsBuilder =>
        AddParameter(builder, new WebApiParameter(name, "header", typeof(string), required, description));

    /// <summary>
    /// Marks the route (or group) deprecated since <paramref name="since"/>. Responses carry
    /// <c>Deprecation</c> (RFC 9745), <c>Sunset</c> (RFC 8594) when <paramref name="sunset"/> is set and a
    /// <c>Link</c> with <c>rel="deprecation"</c> when <paramref name="link"/> is set; OpenAPI marks it deprecated.
    /// </summary>
    public static T Deprecated<T>(this T builder, DateTimeOffset since, DateTimeOffset? sunset = null, string? link = null) where T : IWebRouteSettingsBuilder
    {
        if (link is not null && (!Uri.TryCreate(link, UriKind.Absolute, out var uri) || uri.Scheme is not ("https" or "http")))
            throw new ArgumentException("The deprecation link must be an absolute http(s) URL.", nameof(link));
        if (sunset < since)
            throw new ArgumentException("The sunset cannot be before the deprecation.", nameof(sunset));
        builder.Settings.Api.DeprecatedAt = since;
        builder.Settings.Api.Sunset = sunset;
        builder.Settings.Api.DeprecationLink = link is null ? null : new Uri(link).AbsoluteUri;
        return builder;
    }

    /// <summary>Leaves the route (or every route of the group) out of the OpenAPI document.</summary>
    public static T ExcludeFromOpenApi<T>(this T builder) where T : IWebRouteSettingsBuilder
    {
        builder.Settings.Api.Hidden = true;
        return builder;
    }

    private static T SetRequest<T>(T builder, Type type, string contentType) where T : IWebRouteSettingsBuilder
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(contentType);
        builder.Settings.Api.RequestType = type;
        builder.Settings.Api.RequestContentType = contentType;
        return builder;
    }

    private static T Add<T>(T builder, WebApiResponse response) where T : IWebRouteSettingsBuilder
    {
        builder.Settings.Api.Responses.RemoveAll(r => r.StatusCode == response.StatusCode);
        builder.Settings.Api.Responses.Add(response);
        return builder;
    }

    private static T AddParameter<T>(T builder, WebApiParameter parameter) where T : IWebRouteSettingsBuilder
    {
        if (parameter.Name.Length == 0)
            throw new ArgumentException("A parameter needs a name.", nameof(parameter));
        builder.Settings.Api.Parameters.RemoveAll(p => p.Name == parameter.Name && p.In == parameter.In);
        builder.Settings.Api.Parameters.Add(parameter);
        return builder;
    }
}
