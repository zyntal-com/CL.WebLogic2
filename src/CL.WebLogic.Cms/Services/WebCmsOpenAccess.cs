using CL.WebLogic.Cms.Models;
using Microsoft.AspNetCore.Http;

namespace CL.WebLogic.Cms.Services;

/// <summary>The default <see cref="IWebCmsEntryAccess"/>: every published entry is public.</summary>
public sealed class WebCmsOpenAccess : IWebCmsEntryAccess
{
    /// <inheritdoc/>
    public ValueTask<bool> CanReadAsync(WebCmsEntry entry, HttpContext? httpContext, CancellationToken cancellationToken) => ValueTask.FromResult(true);

    /// <inheritdoc/>
    public bool SameForEveryAnonymousReader => true;
}
