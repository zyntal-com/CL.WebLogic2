namespace CL.WebLogic.Seo.Services;

/// <summary>
/// Tells IndexNow search engines about added, changed or deleted pages (<c>WebSitemapOptions.IndexNowKey</c>).
/// URLs are collected for <c>IndexNowDelaySeconds</c> and posted together, at most 10,000 per post. Without a key,
/// or for URLs not on <c>PublicBaseUrl</c>'s host, nothing is sent.
/// </summary>
public interface IWebIndexNow
{
    /// <summary>Queues local paths (<c>/posts/hello</c>) or absolute URLs on the site's host.</summary>
    void Submit(IEnumerable<string> pathsOrUrls);
}
