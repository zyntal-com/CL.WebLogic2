using CL.WebLogic.Auth.ApiKeys;
using CL.WebLogic.Configuration.Services;
using CL.WebLogic.Hosting.Services;
using CL.WebLogic.Realtime.Models;
using CL.WebLogic.Security.Authorization;
using CL.WebLogic.Security.Sessions;
using Microsoft.Extensions.Hosting;

namespace CL.WebLogic.Realtime.Services;

/// <summary>
/// Closes realtime connections that no longer hold. Every <c>Realtime.SessionCheckSeconds</c>, for this node's open
/// connections: a session that was revoked (on any node), evicted, signed out or has expired closes its connections,
/// API keys and OAuth grants are re-checked (the key store, and <see cref="IWebRealtimeGrantCheck"/>), a credential
/// past its expiry (a bearer token's <c>exp</c>) closes, and the groups and permissions of every signed-in connection
/// are resolved again (<see cref="WebPermissionService"/>, as for a request): a connection whose rights changed closes.
/// The client reconnects with whatever identity it has now. Same-node changes close at once through events
/// (<see cref="RealtimeStartupService"/>); this check covers the rest. A failing lookup keeps the connections it
/// concerns and is tried again next round; it does not stop the other checks.
/// </summary>
public sealed partial class RealtimeSessionMonitor : BackgroundService
{
    private static readonly TimeSpan IdlePoll = TimeSpan.FromSeconds(30);

    private readonly WebRealtimeHub _hub;
    private readonly IWebSessionStore _sessions;
    private readonly WebLogicConfigHolder _config;
    private readonly IWebLogicContext _context;
    private readonly TimeProvider _time;
    private readonly IWebApiKeyStore? _apiKeys;
    private readonly IWebRealtimeGrantCheck[] _grants;
    private readonly WebPermissionService? _permissions;

    /// <summary>Creates the monitor.</summary>
    public RealtimeSessionMonitor(WebRealtimeHub hub, IWebSessionStore sessions, WebLogicConfigHolder config, IWebLogicContext context, TimeProvider? time = null,
        IWebApiKeyStore? apiKeys = null, IEnumerable<IWebRealtimeGrantCheck>? grants = null)
        : this(hub, sessions, config, context, time, apiKeys, grants, null)
    {
    }

    /// <summary>Creates the monitor; with <paramref name="permissions"/>, connections whose groups or permissions changed close too.</summary>
    public RealtimeSessionMonitor(WebRealtimeHub hub, IWebSessionStore sessions, WebLogicConfigHolder config, IWebLogicContext context, TimeProvider? time,
        IWebApiKeyStore? apiKeys, IEnumerable<IWebRealtimeGrantCheck>? grants, WebPermissionService? permissions)
    {
        _permissions = permissions;
        _apiKeys = apiKeys;
        _grants = [.. grants ?? []];
        _hub = hub ?? throw new ArgumentNullException(nameof(hub));
        _sessions = sessions ?? throw new ArgumentNullException(nameof(sessions));
        _config = config ?? throw new ArgumentNullException(nameof(config));
        _context = context ?? throw new ArgumentNullException(nameof(context));
        _time = time ?? TimeProvider.System;
    }

    /// <summary>Checks every open connection once; returns how many were closed.</summary>
    public async Task<int> CheckAsync(CancellationToken cancellationToken)
    {
        var now = _time.GetUtcNow();
        var closed = 0;
        foreach (var connection in _hub.Connections.Where(c => c.Identity.ExpiresAt <= now))
        {
            _hub.Disconnect(connection);
            closed++;
        }

        var liveSessions = new Dictionary<string, WebSessionRecord>(StringComparer.Ordinal);
        foreach (var idHash in _hub.Connections.Select(c => c.Identity.SessionId).OfType<string>().Distinct(StringComparer.Ordinal).ToList())
        {
            var record = await LookupAsync("session", () => _sessions.GetAsync(idHash, cancellationToken), cancellationToken).ConfigureAwait(false);
            if (!record.Ok)
                continue;
            if (RealtimeCredentials.SessionLive(record.Value, now))
                liveSessions[idHash] = record.Value!;
            else
                closed += _hub.CloseSession(idHash);
        }
        var liveKeys = new Dictionary<string, WebApiKey>(StringComparer.Ordinal);
        foreach (var keyId in _hub.Connections.Select(c => c.Identity.ApiKeyId).OfType<string>().Distinct(StringComparer.Ordinal).ToList())
        {
            if (_apiKeys is null)
                break;
            var key = await LookupAsync("API key", () => _apiKeys.FindByIdAsync(keyId, cancellationToken), cancellationToken).ConfigureAwait(false);
            if (!key.Ok)
                continue;
            if (RealtimeCredentials.ApiKeyActive(key.Value, now))
                liveKeys[keyId] = key.Value!;
            else
                closed += _hub.CloseApiKey(keyId);
        }
        foreach (var grantId in _hub.Connections.Select(c => c.Identity.GrantId).OfType<string>().Distinct(StringComparer.Ordinal).ToList())
        {
            var active = await LookupAsync("grant", () => RealtimeCredentials.GrantActiveAsync(_grants, grantId, cancellationToken), cancellationToken).ConfigureAwait(false);
            if (active is { Ok: true, Value: false })
                closed += _hub.CloseGrant(grantId);
        }
        closed += await CheckRightsAsync(liveSessions, liveKeys, cancellationToken).ConfigureAwait(false);
        if (closed > 0)
            _context.Logger.Debug($"Closed {closed} realtime connections whose session, credential or rights changed");
        return closed;
    }

    /// <inheritdoc/>
    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        try
        {
            while (!stoppingToken.IsCancellationRequested)
            {
                // Read every round, so a config change applies without a restart.
                var seconds = _config.Current.Realtime.SessionCheckSeconds;
                await Task.Delay(seconds > 0 ? TimeSpan.FromSeconds(seconds) : IdlePoll, _time, stoppingToken).ConfigureAwait(false);
                if (seconds <= 0 || !_config.Current.Realtime.Enabled || _hub.ConnectionCount == 0)
                    continue;
                try
                {
                    await CheckAsync(stoppingToken).ConfigureAwait(false);
                }
                // A store timeout (TaskCanceledException) is an ordinary failure, not shutdown: keep checking.
                catch (Exception ex) when (ex is not OperationCanceledException || !stoppingToken.IsCancellationRequested)
                {
                    _context.Logger.Warning($"Realtime session check failed: {ex.Message}");
                }
            }
        }
        catch (OperationCanceledException) when (stoppingToken.IsCancellationRequested)
        {
            // Shutdown.
        }
    }

    // One lookup: a failure (store unreachable, timeout) keeps the connections it concerns until the next round.
    private async Task<(bool Ok, T? Value)> LookupAsync<T>(string what, Func<Task<T>> lookup, CancellationToken cancellationToken)
    {
        try
        {
            return (true, await lookup().ConfigureAwait(false));
        }
        catch (Exception ex) when (ex is not OperationCanceledException || !cancellationToken.IsCancellationRequested)
        {
            _context.Logger.Warning($"Realtime check: a {what} lookup failed; its connections stay open until the next round. {ex.Message}");
            return (false, default);
        }
    }
}
