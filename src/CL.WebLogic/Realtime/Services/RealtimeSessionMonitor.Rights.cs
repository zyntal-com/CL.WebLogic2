using CL.WebLogic.Auth.ApiKeys;
using CL.WebLogic.Realtime.Models;
using CL.WebLogic.Security.Identity;
using CL.WebLogic.Security.Sessions;

namespace CL.WebLogic.Realtime.Services;

public sealed partial class RealtimeSessionMonitor
{
    // Groups, permissions and Internal membership of every signed-in connection, resolved again as a request would
    // resolve them now (session connections from their session as stored, others from the identity they opened with).
    // A connection whose rights changed closes; the client reconnects with the new ones.
    private async Task<int> CheckRightsAsync(Dictionary<string, WebSessionRecord> liveSessions, Dictionary<string, WebApiKey> liveKeys, CancellationToken cancellationToken)
    {
        if (_permissions is null)
            return 0;
        var internalPermission = _config.Current.Realtime.InternalPermission;
        var resolved = new Dictionary<object, Rights?>();
        var closed = 0;
        foreach (var connection in _hub.Connections)
        {
            var identity = connection.Identity;
            if (!identity.IsAuthenticated)
                continue;
            WebIdentity? source;
            object key;
            if (identity.SessionId is { } sessionId)
            {
                if (!liveSessions.TryGetValue(sessionId, out var record))
                    continue; // closed above, or its lookup failed this round
                key = sessionId;
                source = RealtimeCredentials.SessionIdentity(record);
            }
            else if (identity.ApiKeyId is { } keyId && _apiKeys is not null)
            {
                if (!liveKeys.TryGetValue(keyId, out var apiKey) || identity.Source is not { } opened)
                    continue;
                key = "key:" + keyId;
                source = RealtimeCredentials.ApiKeyIdentity(opened, apiKey);
            }
            else
            {
                source = identity.Source;
                key = (object?)source ?? connection;
            }
            if (source is null)
                continue;

            if (!resolved.TryGetValue(key, out var rights))
            {
                var permissions = await LookupAsync("permission", async () => await _permissions.ResolveAsync(source, cancellationToken).ConfigureAwait(false), cancellationToken).ConfigureAwait(false);
                rights = permissions.Ok
                    ? new Rights(source.UserId, source.Groups, permissions.Value!, WebPermissionMatcher.Grants(permissions.Value!, internalPermission))
                    : null;
                resolved[key] = rights;
            }
            if (rights is not null && !rights.Match(identity))
            {
                _hub.Disconnect(connection);
                closed++;
            }
        }
        return closed;
    }

    private sealed record Rights(string? UserId, IReadOnlyCollection<string> Groups, IReadOnlyCollection<string> Permissions, bool IsInternal)
    {
        public bool Match(WebRealtimeIdentity identity) =>
            string.Equals(UserId, identity.UserId, StringComparison.Ordinal)
            && IsInternal == identity.IsInternal
            && SameSet(Groups, identity.Groups)
            && SameSet(Permissions, identity.Permissions);

        private static bool SameSet(IReadOnlyCollection<string> now, IReadOnlyList<string> then) =>
            new HashSet<string>(now, StringComparer.OrdinalIgnoreCase).SetEquals(then);
    }
}
