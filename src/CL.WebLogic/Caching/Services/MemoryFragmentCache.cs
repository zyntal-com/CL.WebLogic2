using System.Collections.Concurrent;
using CL.WebLogic.Caching.Models;
using CL.WebLogic.Configuration.Services;
using Microsoft.Extensions.Caching.Memory;

namespace CL.WebLogic.Caching.Services;

/// <summary>
/// In-process fragment cache: bounded entry count, tag index, single-flight factories, and stale-while-revalidate
/// (<see cref="WebFragmentCacheOptions.StaleFor"/>): an expired value is served while one background call refreshes it.
/// A factory runs detached from the caller that started it (with <see cref="CancellationToken.None"/>), and a stale
/// refresh runs after that caller's request ended, so factories must not use request-scoped services or the request's
/// token: use <c>request.Cache</c>'s overloads that give the factory its own DI scope. A failed background refresh is
/// logged; a caller that waited for someone else's factory runs its own when that one was cancelled or used a disposed
/// service.
/// </summary>
public sealed class MemoryFragmentCache : IWebFragmentCache, IDisposable, Security.Services.IWebNodeLocalStore
{
    private readonly MemoryCache _cache;
    private readonly WebLogicConfigHolder _config;
    private readonly ConcurrentDictionary<string, Lazy<Task<object?>>> _inflight = new(StringComparer.Ordinal);
    private readonly Dictionary<string, HashSet<string>> _tags = new(StringComparer.Ordinal);
    private readonly Lock _tagLock = new();
    private readonly TimeProvider _time;
    private readonly Hosting.Services.IWebLogicContext? _context;

    /// <summary>Creates the cache.</summary>
    public MemoryFragmentCache(WebLogicConfigHolder config) : this(config, TimeProvider.System)
    {
    }

    /// <summary>Creates the cache with a clock for freshness (tests).</summary>
    public MemoryFragmentCache(WebLogicConfigHolder config, TimeProvider time) : this(config, time, null)
    {
    }

    /// <summary>Creates the cache with a clock and a logger for failed background refreshes.</summary>
    public MemoryFragmentCache(WebLogicConfigHolder config, TimeProvider time, Hosting.Services.IWebLogicContext? context)
    {
        _context = context;
        _config = config ?? throw new ArgumentNullException(nameof(config));
        _time = time ?? throw new ArgumentNullException(nameof(time));
        _cache = new MemoryCache(new MemoryCacheOptions { SizeLimit = config.Current.Cache.FragmentMaxEntries });
    }

    /// <inheritdoc/>
    public async ValueTask<T> GetOrAddAsync<T>(string key, Func<CancellationToken, ValueTask<T>> factory, WebFragmentCacheOptions? options, CancellationToken cancellationToken)
    {
        ArgumentException.ThrowIfNullOrEmpty(key);
        ArgumentNullException.ThrowIfNull(factory);
        if (_cache.TryGetValue(key, out var cached) && cached is Box box)
        {
            if (box.FreshUntil is not { } freshUntil || _time.GetUtcNow() < freshUntil)
                return (T)box.Value!;
            // Stale: answer now, refresh once in the background (a failed refresh keeps the stale value until it expires).
            var refresh = _inflight.GetOrAdd(key, _ => new Lazy<Task<object?>>(() => CreateAsync(key, factory, options)));
            _ = refresh.Value.ContinueWith(
                (task, state) =>
                {
                    var cache = (MemoryFragmentCache)state!;
                    if (task.Exception?.GetBaseException() is { } error)
                        cache._context?.Logger.Warning($"Fragment cache: refreshing '{key}' in the background failed; the stale value is kept until it expires. {error.GetType().Name}: {error.Message}");
                    cache._inflight.TryRemove(new KeyValuePair<string, Lazy<Task<object?>>>(key, refresh));
                },
                this, CancellationToken.None, TaskContinuationOptions.ExecuteSynchronously, TaskScheduler.Default);
            return (T)box.Value!;
        }

        // The factory runs detached from the first caller's token so a cancelled caller doesn't fail the others.
        var mine = new Lazy<Task<object?>>(() => CreateAsync(key, factory, options));
        var lazy = _inflight.GetOrAdd(key, mine);
        try
        {
            return (T)(await lazy.Value.WaitAsync(cancellationToken).ConfigureAwait(false))!;
        }
        // Someone else's factory was cancelled or used a service of a request that has ended (it captured that
        // request's token or scope): that says nothing about this caller, which runs its own factory instead.
        catch (Exception ex) when (!ReferenceEquals(lazy, mine) && !cancellationToken.IsCancellationRequested
            && ex is OperationCanceledException or ObjectDisposedException)
        {
            _inflight.TryRemove(new KeyValuePair<string, Lazy<Task<object?>>>(key, lazy));
            return (T)(await CreateAsync(key, factory, options).WaitAsync(cancellationToken).ConfigureAwait(false))!;
        }
        finally
        {
            if (lazy.Value.IsCompleted)
                _inflight.TryRemove(new KeyValuePair<string, Lazy<Task<object?>>>(key, lazy));
        }
    }

    /// <inheritdoc/>
    public void Remove(string key) => _cache.Remove(key);

    /// <inheritdoc/>
    public int EvictTags(IEnumerable<string> tags)
    {
        ArgumentNullException.ThrowIfNull(tags);
        var keys = new HashSet<string>(StringComparer.Ordinal);
        lock (_tagLock)
        {
            foreach (var tag in tags)
            {
                if (_tags.Remove(tag, out var tagged))
                    keys.UnionWith(tagged);
            }
        }
        foreach (var key in keys)
            _cache.Remove(key);
        return keys.Count;
    }

    /// <summary>Entries currently cached.</summary>
    public int Count => _cache.Count;

    /// <inheritdoc/>
    public void Dispose() => _cache.Dispose();

    private async Task<object?> CreateAsync<T>(string key, Func<CancellationToken, ValueTask<T>> factory, WebFragmentCacheOptions? options)
    {
        var value = await factory(CancellationToken.None).ConfigureAwait(false);
        var tags = options?.Tags ?? [];
        var duration = options?.Duration ?? TimeSpan.FromSeconds(_config.Current.Cache.DefaultFragmentSeconds);
        var stale = options?.StaleFor is { } s && s > TimeSpan.Zero ? s : TimeSpan.Zero;
        var entry = new MemoryCacheEntryOptions
        {
            Size = 1,
            AbsoluteExpirationRelativeToNow = duration + stale
        };
        if (tags.Count > 0)
        {
            lock (_tagLock)
            {
                foreach (var tag in tags)
                {
                    if (!_tags.TryGetValue(tag, out var keys))
                        _tags[tag] = keys = new HashSet<string>(StringComparer.Ordinal);
                    keys.Add(key);
                }
            }
            // Eviction callbacks run later, on the thread pool: when a successor already holds the key (it replaced this
            // entry, or was added after this one expired) it is tagged again, and untagging would make it unevictable.
            entry.RegisterPostEvictionCallback((evictedKey, evicted, reason, _) =>
            {
                if (reason == EvictionReason.Replaced
                    || (_cache.TryGetValue(evictedKey, out var current) && !ReferenceEquals(current, evicted)))
                    return;
                Untag((string)evictedKey, tags);
            });
        }
        _cache.Set(key, new Box(value, stale > TimeSpan.Zero ? _time.GetUtcNow() + duration : null), entry);
        return value;
    }

    private void Untag(string key, IReadOnlyList<string> tags)
    {
        lock (_tagLock)
        {
            foreach (var tag in tags)
            {
                if (_tags.TryGetValue(tag, out var keys) && keys.Remove(key) && keys.Count == 0)
                    _tags.Remove(tag);
            }
        }
    }

    private sealed record Box(object? Value, DateTimeOffset? FreshUntil);
}
