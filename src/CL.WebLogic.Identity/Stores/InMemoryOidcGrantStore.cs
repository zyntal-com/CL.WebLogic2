using System.Collections.Concurrent;
using CL.WebLogic.Identity.Models;
using CL.WebLogic.Security.Services;

namespace CL.WebLogic.Identity.Stores;

/// <summary>The default <see cref="IWebOidcGrantStore"/>: in memory, one node, lost on restart.</summary>
public sealed class InMemoryOidcGrantStore : IWebOidcGrantStore, IWebNodeLocalStore
{
    private readonly ConcurrentDictionary<string, WebOidcGrant> _grants = new(StringComparer.Ordinal);
    private readonly ConcurrentDictionary<string, WebOidcAuthorizationCode> _codes = new(StringComparer.Ordinal);
    private readonly ConcurrentDictionary<string, WebOidcPendingAuthorization> _pending = new(StringComparer.Ordinal);
    private readonly ConcurrentDictionary<string, WebOidcRefreshToken> _refresh = new(StringComparer.Ordinal);
    private readonly ConcurrentDictionary<string, WebOidcOpaqueToken> _access = new(StringComparer.Ordinal);
    private readonly ConcurrentDictionary<string, DateTimeOffset> _revokedAccess = new(StringComparer.Ordinal);
    private readonly ConcurrentDictionary<(string User, string Client), WebOidcConsent> _consents = new();
    private readonly Lock _lock = new();

    /// <inheritdoc/>
    public Task SaveGrantAsync(WebOidcGrant grant, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(grant);
        _grants[grant.Id] = grant;
        return Task.CompletedTask;
    }

    /// <inheritdoc/>
    public Task<WebOidcGrant?> FindGrantAsync(string grantId, CancellationToken cancellationToken) =>
        Task.FromResult(_grants.GetValueOrDefault(grantId));

    /// <inheritdoc/>
    public Task<IReadOnlyList<WebOidcGrant>> FindGrantsByUserAsync(string userId, CancellationToken cancellationToken) =>
        Task.FromResult<IReadOnlyList<WebOidcGrant>>([.. _grants.Values.Where(g => string.Equals(g.UserId, userId, StringComparison.Ordinal))]);

    /// <inheritdoc/>
    public Task<bool> RevokeGrantAsync(string grantId, DateTimeOffset now, CancellationToken cancellationToken)
    {
        bool revoked;
        lock (_lock)
        {
            revoked = _grants.TryGetValue(grantId, out var grant) && grant.RevokedAt is null;
            if (revoked)
                _grants[grantId] = grant! with { RevokedAt = now };
        }
        foreach (var token in _refresh.Values.Where(t => t.GrantId == grantId))
            _refresh.TryRemove(token.TokenHash, out _);
        foreach (var token in _access.Values.Where(t => t.GrantId == grantId))
            _access.TryRemove(token.TokenHash, out _);
        return Task.FromResult(revoked);
    }

    /// <inheritdoc/>
    public Task SaveCodeAsync(WebOidcAuthorizationCode code, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(code);
        _codes[code.CodeHash] = code;
        return Task.CompletedTask;
    }

    /// <inheritdoc/>
    public Task<WebOidcAuthorizationCode?> RedeemCodeAsync(string codeHash, DateTimeOffset now, CancellationToken cancellationToken)
    {
        lock (_lock)
        {
            if (!_codes.TryGetValue(codeHash, out var code))
                return Task.FromResult<WebOidcAuthorizationCode?>(null);
            if (code.RedeemedAt is null)
                _codes[codeHash] = code with { RedeemedAt = now };
            return Task.FromResult<WebOidcAuthorizationCode?>(code);
        }
    }

    /// <inheritdoc/>
    public Task SavePendingAsync(WebOidcPendingAuthorization pending, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(pending);
        _pending[pending.HandleHash] = pending;
        return Task.CompletedTask;
    }

    /// <inheritdoc/>
    public Task<WebOidcPendingAuthorization?> FindPendingAsync(string handleHash, DateTimeOffset now, CancellationToken cancellationToken) =>
        Task.FromResult(_pending.TryGetValue(handleHash, out var pending) && pending.ExpiresAt > now ? pending : null);

    /// <inheritdoc/>
    public Task<WebOidcPendingAuthorization?> TakePendingAsync(string handleHash, DateTimeOffset now, CancellationToken cancellationToken) =>
        Task.FromResult(_pending.TryRemove(handleHash, out var pending) && pending.ExpiresAt > now ? pending : null);

    /// <inheritdoc/>
    public Task SaveRefreshTokenAsync(WebOidcRefreshToken token, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(token);
        _refresh[token.TokenHash] = token;
        return Task.CompletedTask;
    }

    /// <inheritdoc/>
    public Task<WebOidcRefreshToken?> FindRefreshTokenAsync(string tokenHash, CancellationToken cancellationToken) =>
        Task.FromResult(_refresh.GetValueOrDefault(tokenHash));

    /// <inheritdoc/>
    public Task<bool> TryUseRefreshTokenAsync(string tokenHash, DateTimeOffset usedAt, string protectedResponse, CancellationToken cancellationToken)
    {
        lock (_lock)
        {
            if (!_refresh.TryGetValue(tokenHash, out var token) || token.UsedAt is not null)
                return Task.FromResult(false);
            _refresh[tokenHash] = token with { UsedAt = usedAt, ProtectedResponse = protectedResponse };
            return Task.FromResult(true);
        }
    }

    /// <inheritdoc/>
    public Task SaveAccessTokenAsync(WebOidcOpaqueToken token, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(token);
        _access[token.TokenHash] = token;
        return Task.CompletedTask;
    }

    /// <inheritdoc/>
    public Task<WebOidcOpaqueToken?> FindAccessTokenAsync(string tokenHash, CancellationToken cancellationToken) =>
        Task.FromResult(_access.GetValueOrDefault(tokenHash));

    /// <inheritdoc/>
    public Task RevokeAccessTokenAsync(string tokenId, DateTimeOffset expiresAt, CancellationToken cancellationToken)
    {
        _revokedAccess[tokenId] = expiresAt;
        foreach (var token in _access.Values.Where(t => t.Id == tokenId))
            _access.TryRemove(token.TokenHash, out _);
        return Task.CompletedTask;
    }

    /// <inheritdoc/>
    public Task<bool> IsAccessTokenRevokedAsync(string tokenId, CancellationToken cancellationToken) =>
        Task.FromResult(_revokedAccess.ContainsKey(tokenId));

    /// <inheritdoc/>
    public Task SaveConsentAsync(WebOidcConsent consent, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(consent);
        _consents[(consent.UserId, consent.ClientId)] = consent;
        return Task.CompletedTask;
    }

    /// <inheritdoc/>
    public Task<WebOidcConsent?> FindConsentAsync(string userId, string clientId, CancellationToken cancellationToken) =>
        Task.FromResult(_consents.GetValueOrDefault((userId, clientId)));

    /// <inheritdoc/>
    public Task<IReadOnlyList<WebOidcConsent>> FindConsentsByUserAsync(string userId, CancellationToken cancellationToken) =>
        Task.FromResult<IReadOnlyList<WebOidcConsent>>([.. _consents.Values.Where(c => c.UserId == userId)]);

    /// <inheritdoc/>
    public Task DeleteConsentAsync(string userId, string clientId, CancellationToken cancellationToken)
    {
        _consents.TryRemove((userId, clientId), out _);
        return Task.CompletedTask;
    }

    /// <inheritdoc/>
    public Task PurgeExpiredAsync(DateTimeOffset now, CancellationToken cancellationToken)
    {
        var keepReplays = now.AddDays(-1);
        foreach (var (key, grant) in _grants)
        {
            if (grant.ExpiresAt < keepReplays || grant.RevokedAt < keepReplays)
                _grants.TryRemove(key, out _);
        }
        foreach (var (key, code) in _codes)
        {
            if (code.ExpiresAt < keepReplays)
                _codes.TryRemove(key, out _);
        }
        foreach (var (key, pending) in _pending)
        {
            if (pending.ExpiresAt <= now)
                _pending.TryRemove(key, out _);
        }
        foreach (var (key, token) in _refresh)
        {
            if (token.ExpiresAt <= now || !_grants.ContainsKey(token.GrantId))
                _refresh.TryRemove(key, out _);
        }
        foreach (var (key, token) in _access)
        {
            if (token.ExpiresAt <= now)
                _access.TryRemove(key, out _);
        }
        foreach (var (key, expiresAt) in _revokedAccess)
        {
            if (expiresAt <= now)
                _revokedAccess.TryRemove(key, out _);
        }
        return Task.CompletedTask;
    }
}
