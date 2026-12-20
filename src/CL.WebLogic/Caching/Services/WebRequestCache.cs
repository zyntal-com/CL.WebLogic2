using CL.WebLogic.Caching.Models;
using CL.WebLogic.Runtime.Models;
using Microsoft.Extensions.DependencyInjection;

namespace CL.WebLogic.Caching.Services;

/// <summary>
/// The fragment cache for the current request (<c>request.Cache</c>); keys are scoped to the tenant,
/// to the theme when a selector (or a preview) picked another than the configured one, and, when localization is
/// enabled, to the request culture.
/// </summary>
public sealed class WebRequestCache
{
    private readonly WebRequestContext _request;
    private readonly IWebFragmentCache _cache;
    private readonly IWebCacheInvalidator _invalidator;

    internal WebRequestCache(WebRequestContext request, IWebFragmentCache cache, IWebCacheInvalidator invalidator)
    {
        _request = request;
        _cache = cache;
        _invalidator = invalidator;
    }

    /// <summary>The cached value for <paramref name="key"/>, or the factory's result.</summary>
    public ValueTask<T> GetOrAddAsync<T>(string key, Func<CancellationToken, ValueTask<T>> factory, TimeSpan? duration = null, IReadOnlyList<string>? tags = null, CancellationToken cancellationToken = default) =>
        _cache.GetOrAddAsync(Scoped(key), factory, new WebFragmentCacheOptions { Duration = duration, Tags = tags ?? [] }, Token(cancellationToken));

    /// <summary>The cached value for <paramref name="key"/>, or the factory's result, with full options (such as <see cref="WebFragmentCacheOptions.StaleFor"/>).</summary>
    public ValueTask<T> GetOrAddAsync<T>(string key, Func<CancellationToken, ValueTask<T>> factory, WebFragmentCacheOptions options, CancellationToken cancellationToken = default) =>
        _cache.GetOrAddAsync(Scoped(key), factory, options, Token(cancellationToken));

    /// <summary>
    /// Like <see cref="GetOrAddAsync{T}(string, Func{CancellationToken, ValueTask{T}}, TimeSpan?, IReadOnlyList{string}?, CancellationToken)"/>,
    /// but the factory gets services from a DI scope of its own, created for that call and disposed after it. Use it when
    /// the factory needs scoped services (a database context): a factory can run after the request that started it
    /// has ended (stale-while-revalidate refreshes, other callers waiting for it), when the request's services are gone.
    /// </summary>
    public ValueTask<T> GetOrAddAsync<T>(string key, Func<IServiceProvider, CancellationToken, ValueTask<T>> factory, TimeSpan? duration = null, IReadOnlyList<string>? tags = null, CancellationToken cancellationToken = default) =>
        _cache.GetOrAddAsync(Scoped(key), InOwnScope(factory), new WebFragmentCacheOptions { Duration = duration, Tags = tags ?? [] }, Token(cancellationToken));

    /// <summary>The scoped-factory overload with full options (such as <see cref="WebFragmentCacheOptions.StaleFor"/>).</summary>
    public ValueTask<T> GetOrAddAsync<T>(string key, Func<IServiceProvider, CancellationToken, ValueTask<T>> factory, WebFragmentCacheOptions options, CancellationToken cancellationToken = default) =>
        _cache.GetOrAddAsync(Scoped(key), InOwnScope(factory), options, Token(cancellationToken));

    /// <summary>Removes one key.</summary>
    public void Remove(string key) => _cache.Remove(Scoped(key));

    /// <summary>Evicts pages and fragments tagged with any of <paramref name="tags"/>.</summary>
    public ValueTask EvictTagsAsync(params string[] tags) => _invalidator.EvictTagsAsync(tags, _request.HttpContext.RequestAborted);

    private string Scoped(string key)
    {
        ArgumentException.ThrowIfNullOrEmpty(key);
        var culture = Localization.Models.WebRequestCulture.Get(_request.HttpContext);
        return "t:" + (_request.Security.TenantId ?? "") + "|" + Theme() + (culture is null ? "" : "c:" + culture.Name + "|") + key;
    }

    private string Theme()
    {
        if (_request.HttpContext.RequestServices?.GetService(typeof(Theming.Services.WebActiveTheme)) is not Theming.Services.WebActiveTheme active)
            return string.Empty;
        var selected = active.For(_request.HttpContext).RootPath;
        return string.Equals(selected, active.Configured.RootPath, StringComparison.OrdinalIgnoreCase) ? string.Empty : "th:" + Path.GetFileName(selected) + "|";
    }

    private Func<CancellationToken, ValueTask<T>> InOwnScope<T>(Func<IServiceProvider, CancellationToken, ValueTask<T>> factory)
    {
        ArgumentNullException.ThrowIfNull(factory);
        // Resolved now, while the request's services are still there; the scope factory itself is a root singleton.
        var scopes = _request.GetRequiredService<IServiceScopeFactory>();
        return async cancellationToken =>
        {
            var scope = scopes.CreateAsyncScope();
            await using (scope.ConfigureAwait(false))
                return await factory(scope.ServiceProvider, cancellationToken).ConfigureAwait(false);
        };
    }

    private CancellationToken Token(CancellationToken cancellationToken) =>
        cancellationToken.CanBeCanceled ? cancellationToken : _request.HttpContext.RequestAborted;
}
