namespace CL.WebLogic.Caching.Models;

/// <summary>How long a fragment lives and which tags evict it.</summary>
public sealed record WebFragmentCacheOptions
{
    /// <summary>Lifetime (default: <c>Cache.DefaultFragmentSeconds</c>).</summary>
    public TimeSpan? Duration { get; init; }

    /// <summary>
    /// How long after <see cref="Duration"/> the old value may still be served while one background call refreshes it
    /// (stale-while-revalidate); null or zero = callers wait for the new value. Evicting a tag removes stale values too.
    /// </summary>
    public TimeSpan? StaleFor { get; init; }

    /// <summary>Tags (evict with <c>IWebCacheInvalidator.EvictTagsAsync</c>).</summary>
    public IReadOnlyList<string> Tags { get; init; } = [];
}
