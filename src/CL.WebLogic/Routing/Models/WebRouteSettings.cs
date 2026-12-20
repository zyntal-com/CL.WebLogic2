namespace CL.WebLogic.Routing.Models;

/// <summary>
/// Mutable route options collected by the fluent builders. Group settings are copied into
/// each route first; route-level calls then override or extend them. Frozen into an
/// immutable <see cref="WebRouteMetadata"/> when the contribution is committed.
/// </summary>
public sealed class WebRouteSettings
{
    /// <summary>Route name (unique per contributor; used by the explorer and link generation).</summary>
    public string? Name { get; set; }

    /// <summary>Description shown in the explorer.</summary>
    public string? Description { get; set; }

    /// <summary>Free-form tags for grouping in the explorer.</summary>
    public List<string> Tags { get; } = [];

    /// <summary>
    /// <c>true</c> to allow anonymous callers, <c>false</c> to require authentication,
    /// <c>null</c> to inherit — routes are secure by default.
    /// </summary>
    public bool? AllowAnonymous { get; set; }

    /// <summary>Caller must be in at least one of these groups.</summary>
    public List<string> RequiredGroups { get; } = [];

    /// <summary>Caller must hold every one of these permissions.</summary>
    public List<string> RequiredPermissions { get; } = [];

    /// <summary>Caller must hold at least one permission of every set (each <c>RequireAnyPermission</c> call adds a set).</summary>
    public List<IReadOnlyList<string>> RequiredAnyPermissions { get; } = [];

    /// <summary>Named authorization policies that must all succeed.</summary>
    public List<string> Policies { get; } = [];

    /// <summary>Cache tags evicted after a successful unsafe request (POST, PUT, PATCH, DELETE answered below 400).</summary>
    public List<string> EvictCacheTags { get; } = [];

    /// <summary>Named CORS policy, or null for none.</summary>
    public string? CorsPolicy { get; set; }

    /// <summary>Named rate-limit policy, or null for the global limit only.</summary>
    public string? RateLimitPolicy { get; set; }

    /// <summary>Maximum request body size in bytes, or null for the toolkit default.</summary>
    public long? MaxBodyBytes { get; set; }

    /// <summary>Named output-cache policy, or null for no output caching.</summary>
    public string? OutputCachePolicy { get; set; }

    /// <summary>
    /// Response compression: <c>null</c> = the site rule (compress when <c>Compression.Enabled</c>
    /// and nothing personal is in the response), <c>false</c> = never, <c>true</c> = also compress
    /// personal responses (only for content no attacker can reflect input into).
    /// </summary>
    public bool? Compression { get; set; }

    /// <summary>Page/API ETags: <c>null</c> = <c>Cache.ETags</c>, <c>true</c> = on, <c>false</c> = off.</summary>
    public bool? ETag { get; set; }

    /// <summary>Allow unsafe methods from cross-site origins (skips the Origin / Sec-Fetch-Site check; cookie sessions still need the CSRF token).</summary>
    public bool AllowCrossSitePost { get; set; }

    /// <summary>No CSRF checks at all, even for cookie sessions: the route authenticates every caller itself.</summary>
    public bool SkipCsrf { get; set; }

    /// <summary><c>X-Robots-Tag</c> value (<c>noindex</c>, <c>noai, noimageai</c>…); null = none (protected routes always get <c>noindex</c>).</summary>
    public string? Robots { get; set; }

    /// <summary>Serve a Markdown version of the page at <c>{path}.md</c> (and for <c>Accept: text/markdown</c> when enabled).</summary>
    public bool? Markdown { get; set; }

    /// <summary>Route-scoped middleware, run in order after the security pipeline.</summary>
    public List<IWebMiddleware> Middleware { get; } = [];

    /// <summary>Layout for page templates that declare none (e.g. an admin area's own look).</summary>
    public string? Layout { get; set; }

    /// <summary>Sign-in page for this route or area (null = <c>Security.LoginPath</c>).</summary>
    public string? LoginPath { get; set; }

    /// <summary>Page signed-in users are sent to when access is denied (null = a 403 response).</summary>
    public string? AccessDeniedPath { get; set; }

    /// <summary>Step-up: how recently the user must have proven their credentials (null = no requirement).</summary>
    public TimeSpan? RecentSignInMaxAge { get; set; }

    /// <summary>
    /// Sets of methods the recent sign-in must have used, all of one set (with
    /// <see cref="RecentSignInMaxAge"/>; empty = any method).
    /// </summary>
    public List<IReadOnlyList<string>> RecentSignInAlternatives { get; } = [];

    /// <summary>Extra Content-Security-Policy sources for these routes.</summary>
    public Security.Models.WebCspAdditions Csp { get; } = new();

    /// <summary>OpenAPI documentation and versioning.</summary>
    public WebApiDescription Api { get; } = new();

    /// <summary>Copies every value from <paramref name="source"/> into this instance (used for group inheritance).</summary>
    public void InheritFrom(WebRouteSettings source)
    {
        ArgumentNullException.ThrowIfNull(source);
        AllowAnonymous ??= source.AllowAnonymous;
        CorsPolicy ??= source.CorsPolicy;
        RateLimitPolicy ??= source.RateLimitPolicy;
        MaxBodyBytes ??= source.MaxBodyBytes;
        OutputCachePolicy ??= source.OutputCachePolicy;
        Compression ??= source.Compression;
        ETag ??= source.ETag;
        Robots ??= source.Robots;
        Markdown ??= source.Markdown;
        AllowCrossSitePost |= source.AllowCrossSitePost;
        SkipCsrf |= source.SkipCsrf;
        Tags.InsertRange(0, source.Tags.Except(Tags, StringComparer.OrdinalIgnoreCase));
        RequiredGroups.InsertRange(0, source.RequiredGroups.Except(RequiredGroups, StringComparer.OrdinalIgnoreCase));
        RequiredPermissions.InsertRange(0, source.RequiredPermissions.Except(RequiredPermissions, StringComparer.OrdinalIgnoreCase));
        RequiredAnyPermissions.InsertRange(0, source.RequiredAnyPermissions);
        Policies.InsertRange(0, source.Policies.Except(Policies, StringComparer.Ordinal));
        EvictCacheTags.InsertRange(0, source.EvictCacheTags.Except(EvictCacheTags, StringComparer.Ordinal));
        Middleware.InsertRange(0, source.Middleware);
        LoginPath ??= source.LoginPath;
        Layout ??= source.Layout;
        AccessDeniedPath ??= source.AccessDeniedPath;
        if (RecentSignInMaxAge is null && source.RecentSignInMaxAge is not null)
        {
            RecentSignInMaxAge = source.RecentSignInMaxAge;
            RecentSignInAlternatives.Clear();
            RecentSignInAlternatives.AddRange(source.RecentSignInAlternatives);
        }
        Csp.MergeFrom(source.Csp);
        Api.InheritFrom(source.Api);
    }
}
