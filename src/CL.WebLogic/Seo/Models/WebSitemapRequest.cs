namespace CL.WebLogic.Seo.Models;

/// <summary>Who a sitemap is built for: the tenant (null without tenancy) and the absolute base URL its links use.</summary>
/// <param name="TenantId">The request's tenant, or null.</param>
/// <param name="BaseUrl">Scheme and host (and path base) without a trailing slash.</param>
public sealed record WebSitemapRequest(string? TenantId, string BaseUrl);
