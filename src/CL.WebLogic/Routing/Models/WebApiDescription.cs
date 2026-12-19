namespace CL.WebLogic.Routing.Models;

/// <summary>
/// How an API route is documented in OpenAPI and versioned: its request and response types, extra
/// parameters, API version and deprecation. Set with <c>Accepts</c>, <c>Produces</c>, <c>WithQueryParameter</c>,
/// <c>MapApiVersion</c> and <c>Deprecated</c>; on a group it applies to every route mapped in it.
/// </summary>
public sealed class WebApiDescription
{
    /// <summary>The request body's .NET type, or null when the route takes no documented body.</summary>
    public Type? RequestType { get; set; }

    /// <summary>The request body's media type.</summary>
    public string RequestContentType { get; set; } = "application/json";

    /// <summary>Documented responses (a route's own replace a group's for the same status).</summary>
    public List<WebApiResponse> Responses { get; } = [];

    /// <summary>Documented query and header parameters.</summary>
    public List<WebApiParameter> Parameters { get; } = [];

    /// <summary>The API version the route belongs to (<c>v1</c>), or null.</summary>
    public string? Version { get; set; }

    /// <summary>When the route was deprecated (sent as <c>Deprecation</c>, RFC 9745), or null.</summary>
    public DateTimeOffset? DeprecatedAt { get; set; }

    /// <summary>When the route stops working (sent as <c>Sunset</c>, RFC 8594), or null.</summary>
    public DateTimeOffset? Sunset { get; set; }

    /// <summary>A page about the deprecation (sent as <c>Link: &lt;…&gt;; rel="deprecation"</c>), or null.</summary>
    public string? DeprecationLink { get; set; }

    /// <summary>Leave the route out of the OpenAPI document.</summary>
    public bool Hidden { get; set; }

    /// <summary>True when the route is deprecated.</summary>
    public bool IsDeprecated => DeprecatedAt is not null;

    /// <summary>Copies what this description does not set itself from a group's.</summary>
    public void InheritFrom(WebApiDescription source)
    {
        ArgumentNullException.ThrowIfNull(source);
        RequestType ??= source.RequestType;
        Version ??= source.Version;
        DeprecatedAt ??= source.DeprecatedAt;
        Sunset ??= source.Sunset;
        DeprecationLink ??= source.DeprecationLink;
        Hidden |= source.Hidden;
        Responses.InsertRange(0, source.Responses.Where(r => Responses.All(own => own.StatusCode != r.StatusCode)));
        Parameters.InsertRange(0, source.Parameters.Where(p => Parameters.All(own => own.Name != p.Name || own.In != p.In)));
    }

    /// <summary>A copy that later builder calls cannot change.</summary>
    public WebApiDescription Clone()
    {
        var copy = new WebApiDescription
        {
            RequestType = RequestType,
            RequestContentType = RequestContentType,
            Version = Version,
            DeprecatedAt = DeprecatedAt,
            Sunset = Sunset,
            DeprecationLink = DeprecationLink,
            Hidden = Hidden
        };
        copy.Responses.AddRange(Responses);
        copy.Parameters.AddRange(Parameters);
        return copy;
    }
}
