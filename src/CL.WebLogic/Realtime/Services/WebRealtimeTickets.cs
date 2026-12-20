using System.Security.Cryptography;
using System.Text.Json;
using CL.WebLogic.Auth.ApiKeys;
using CL.WebLogic.Auth.Tokens;
using CL.WebLogic.Configuration.Services;
using CL.WebLogic.Realtime.Models;
using CL.WebLogic.Security.Identity;
using CL.WebLogic.Security.Sessions;
using Microsoft.AspNetCore.DataProtection;

namespace CL.WebLogic.Realtime.Services;

/// <summary>
/// Short-lived, protected connection tickets for clients that cannot send the session cookie
/// (another origin, native apps): <c>?ticket=…</c> on the SSE or WebSocket URL. A ticket opens
/// one connection (spent through <see cref="IWebOneTimeUseStore"/>, shared in a cluster); clients fetch
/// a new one for every connection, reconnects included.
/// </summary>
public sealed class WebRealtimeTickets
{
    private readonly IDataProtector _protector;
    private readonly WebLogicConfigHolder _config;
    private readonly IWebOneTimeUseStore _oneTime;
    private readonly TimeProvider _time;
    private readonly IWebApiKeyStore? _apiKeys;
    private readonly IWebRealtimeGrantCheck[] _grants;
    private readonly IWebSessionStore? _sessions;

    /// <summary>Creates the service.</summary>
    public WebRealtimeTickets(IDataProtectionProvider protection, WebLogicConfigHolder config, IWebOneTimeUseStore oneTime, TimeProvider? time = null,
        IWebApiKeyStore? apiKeys = null, IEnumerable<IWebRealtimeGrantCheck>? grants = null)
        : this(protection, config, oneTime, time, apiKeys, grants, null)
    {
    }

    /// <summary>Creates the service; with <paramref name="sessions"/>, a ticket from a session that has ended opens nothing.</summary>
    public WebRealtimeTickets(IDataProtectionProvider protection, WebLogicConfigHolder config, IWebOneTimeUseStore oneTime, TimeProvider? time,
        IWebApiKeyStore? apiKeys, IEnumerable<IWebRealtimeGrantCheck>? grants, IWebSessionStore? sessions)
    {
        _sessions = sessions;
        _apiKeys = apiKeys;
        _grants = [.. grants ?? []];
        _oneTime = oneTime ?? throw new ArgumentNullException(nameof(oneTime));
        _protector = (protection ?? throw new ArgumentNullException(nameof(protection))).CreateProtector("CL.WebLogic.Realtime.Ticket.v1");
        _config = config ?? throw new ArgumentNullException(nameof(config));
        _time = time ?? TimeProvider.System;
    }

    /// <summary>Issues a ticket for <paramref name="identity"/>; returns it with its expiry.</summary>
    public (string Ticket, DateTimeOffset ExpiresAt) Issue(WebRealtimeIdentity identity)
    {
        ArgumentNullException.ThrowIfNull(identity);
        var expires = _time.GetUtcNow().AddSeconds(_config.Current.Realtime.TicketSeconds);
        var source = identity.Source;
        var payload = new Payload(identity.UserId, identity.TenantId, [.. identity.Groups], [.. identity.Permissions], identity.IsInternal, expires.ToUnixTimeSeconds(),
            identity.SessionId, identity.ApiKeyId, Convert.ToHexStringLower(RandomNumberGenerator.GetBytes(16)), identity.GrantId,
            identity.ExpiresAt?.ToUnixTimeSeconds(), source?.Scheme, source?.UserName, source is null ? null : [.. source.Permissions], source is null ? null : [.. source.Scopes]);
        return (_protector.Protect(JsonSerializer.Serialize(payload)), expires);
    }

    /// <summary>
    /// The identity in a valid, unexpired ticket that was not used before, and spends it; otherwise null. A ticket
    /// whose session ended, whose credential expired, or whose API key or OAuth grant was revoked since it was issued
    /// (on any node) opens nothing.
    /// </summary>
    public async ValueTask<WebRealtimeIdentity?> RedeemAsync(string? ticket, CancellationToken cancellationToken)
    {
        if (Read(ticket, out var id, out var expiresAt) is not { } identity || id is null)
            return null;
        var now = _time.GetUtcNow();
        if (identity.ExpiresAt <= now)
            return null;
        if (identity.SessionId is { } sessionId && _sessions is not null
            && !RealtimeCredentials.SessionLive(await _sessions.GetAsync(sessionId, cancellationToken).ConfigureAwait(false), now))
            return null;
        if (!await RealtimeCredentials.ActiveAsync(identity, _apiKeys, _grants, now, cancellationToken).ConfigureAwait(false))
            return null;
        return await _oneTime.TryUseAsync("realtime-ticket:" + id, expiresAt, cancellationToken).ConfigureAwait(false) ? identity : null;
    }

    private WebRealtimeIdentity? Read(string? ticket, out string? id, out DateTimeOffset expiresAt)
    {
        id = null;
        expiresAt = default;
        if (string.IsNullOrEmpty(ticket) || ticket.Length > 8192)
            return null;
        try
        {
            var payload = JsonSerializer.Deserialize<Payload>(_protector.Unprotect(ticket));
            if (payload is null || payload.ExpiresAt < _time.GetUtcNow().ToUnixTimeSeconds())
                return null;
            id = payload.Id;
            expiresAt = DateTimeOffset.FromUnixTimeSeconds(payload.ExpiresAt);
            return new WebRealtimeIdentity
            {
                UserId = payload.UserId,
                SessionId = payload.SessionId,
                ApiKeyId = payload.ApiKeyId,
                GrantId = payload.GrantId,
                TenantId = payload.TenantId,
                Groups = payload.Groups ?? [],
                Permissions = payload.Permissions ?? [],
                IsInternal = payload.IsInternal,
                ExpiresAt = payload.CredentialExpiresAt is { } credentialExpires ? DateTimeOffset.FromUnixTimeSeconds(credentialExpires) : null,
                Source = payload.UserId is null || payload.Scheme is null ? null : new WebIdentity
                {
                    UserId = payload.UserId,
                    UserName = payload.UserName,
                    Scheme = payload.Scheme,
                    TenantId = payload.TenantId,
                    Groups = payload.Groups ?? [],
                    Permissions = payload.OwnPermissions ?? [],
                    Scopes = payload.Scopes ?? [],
                    Claims = Claims(payload)
                }
            };
        }
        catch (Exception ex) when (ex is CryptographicException or JsonException)
        {
            return null;
        }
    }

    // The key and grant ids, so a resolver that looks at them sees them again.
    private static Dictionary<string, string> Claims(Payload payload)
    {
        var claims = new Dictionary<string, string>(StringComparer.Ordinal);
        if (payload.ApiKeyId is not null)
            claims[WebIdentityClaims.KeyId] = payload.ApiKeyId;
        if (payload.GrantId is not null)
            claims[WebIdentityClaims.GrantId] = payload.GrantId;
        return claims;
    }

    private sealed record Payload(string? UserId, string? TenantId, string[]? Groups, string[]? Permissions, bool IsInternal, long ExpiresAt, string? SessionId = null, string? ApiKeyId = null,
        string? Id = null, string? GrantId = null, long? CredentialExpiresAt = null, string? Scheme = null, string? UserName = null, string[]? OwnPermissions = null, string[]? Scopes = null);
}
