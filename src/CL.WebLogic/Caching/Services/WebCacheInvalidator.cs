using Microsoft.AspNetCore.OutputCaching;
using Microsoft.Extensions.Logging;

namespace CL.WebLogic.Caching.Services;

/// <summary>
/// Evicts from the output cache store and the fragment cache, then asks every <see cref="IWebCdnPurger"/> to purge
/// the tags (a failing purger is logged; the local eviction still happened).
/// </summary>
public sealed partial class WebCacheInvalidator : IWebCacheInvalidator
{
    private readonly IWebFragmentCache _fragments;
    private readonly IOutputCacheStore? _output;
    private readonly IReadOnlyList<IWebCdnPurger> _purgers;
    private readonly ILogger<WebCacheInvalidator>? _logger;

    /// <summary>Creates the invalidator.</summary>
    public WebCacheInvalidator(IWebFragmentCache fragments, IOutputCacheStore? output = null, IEnumerable<IWebCdnPurger>? purgers = null, ILogger<WebCacheInvalidator>? logger = null)
    {
        _fragments = fragments ?? throw new ArgumentNullException(nameof(fragments));
        _output = output;
        _purgers = purgers?.ToArray() ?? [];
        _logger = logger;
    }

    /// <inheritdoc/>
    public async ValueTask EvictTagsAsync(IEnumerable<string> tags, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(tags);
        var list = tags.Where(t => !string.IsNullOrEmpty(t)).Distinct(StringComparer.Ordinal).ToList();
        _fragments.EvictTags(list);
        if (_output is not null)
        {
            foreach (var tag in list)
                await _output.EvictByTagAsync(tag, cancellationToken).ConfigureAwait(false);
        }
        foreach (var purger in _purgers)
        {
            try
            {
                await purger.PurgeTagsAsync(list, cancellationToken).ConfigureAwait(false);
            }
            catch (Exception ex) when (ex is not OperationCanceledException)
            {
                if (_logger is not null)
                    LogPurgeFailed(_logger, ex, purger.GetType().Name, string.Join(',', list));
            }
        }
    }

    [LoggerMessage(Level = LogLevel.Warning, Message = "CDN purger {Purger} failed to purge tags {Tags}; the CDN may serve stale copies until they expire.")]
    private static partial void LogPurgeFailed(ILogger logger, Exception exception, string purger, string tags);
}
