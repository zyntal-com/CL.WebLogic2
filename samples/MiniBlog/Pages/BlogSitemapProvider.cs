using System.Runtime.CompilerServices;
using CL.WebLogic.Seo.Models;
using CL.WebLogic.Seo.Services;
using MiniBlog.Data.Posts;

namespace MiniBlog.Pages;

/// <summary>Lists every published post in the sitemap (and so in llms.txt), a page of posts at a time.</summary>
public sealed class BlogSitemapProvider : IWebSitemapProvider
{
    private const int PageSize = 200;
    private readonly BlogPostService _posts;

    /// <summary>Creates the provider.</summary>
    public BlogSitemapProvider(BlogPostService posts) => _posts = posts;

    /// <inheritdoc/>
    public async IAsyncEnumerable<WebSitemapEntry> StreamEntriesAsync(WebSitemapRequest request, [EnumeratorCancellation] CancellationToken cancellationToken)
    {
        for (var page = 1; ; page++)
        {
            var posts = await _posts.PublishedAsync(page, PageSize, null, cancellationToken).ConfigureAwait(false);
            foreach (var post in posts.Items)
                yield return new WebSitemapEntry { Path = post.Url, Title = post.Title, Description = post.Summary, LastModified = post.UpdatedAt };
            if (posts.Items.Count < PageSize)
                yield break;
        }
    }
}
