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

    /// <summary>
    /// True when the answer for an anonymous visitor depends only on the entry, never on the request (client address,
    /// headers, cookies of your own, the time of day), so a page one anonymous visitor may see can be served from the
    /// output cache to every other. Signed-in readers are never served from the output cache. The default is false:
    /// <see cref="WebCmsType.OutputCachePolicy"/> is then ignored, so an access rule cannot be bypassed through a page
    /// cached for someone else.
    /// </summary>
    bool SameForEveryAnonymousReader => false;
}
