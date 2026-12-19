using CL.WebLogic.Cms.Models;
using Microsoft.AspNetCore.Http;

namespace CL.WebLogic.Cms.Services;

/// <summary>
/// Decides who may read a published entry (public pages, listings, the delivery API, the sitemap). The default lets
/// everyone read everything; an app registers its own (<c>web.UseCmsEntryAccess&lt;T&gt;()</c>) to keep some entries for
/// signed-in readers or staff, for example from a field of the published content. Preview links and the management API
/// are not affected.
/// </summary>
public interface IWebCmsEntryAccess
{
    /// <summary>
    /// True when the reader may see the published <paramref name="entry"/>. <paramref name="httpContext"/> is the
    /// request, or <c>null</c> when the entry is listed for the public (the sitemap, llms.txt): answer for an anonymous visitor.
    /// </summary>
    ValueTask<bool> CanReadAsync(WebCmsEntry entry, HttpContext? httpContext, CancellationToken cancellationToken);
}
