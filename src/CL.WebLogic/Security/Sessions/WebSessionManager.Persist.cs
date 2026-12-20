using System.Net;
using CL.WebLogic.Configuration.Models;
using CL.WebLogic.Security.Pipeline;
using Microsoft.AspNetCore.Http;

namespace CL.WebLogic.Security.Sessions;

public sealed partial class WebSessionManager
{
    /// <summary>
    /// True when the stored client-address binding matches: the token-keyed hash
    /// (<see cref="WebSessionTokens.ClientIpHash"/>), or the <see cref="Audit.IWebIpHasher"/> hash that
    /// sessions bound before 5.1 carry (rewritten in the new form on their next save).
    /// </summary>
    private bool ClientIpMatches(WebSessionRecord record, string token, IPAddress? address) =>
        string.Equals(record.ClientIpHash, WebSessionTokens.ClientIpHash(token, address), StringComparison.Ordinal)
        || (record.ClientIpHash is not null && string.Equals(record.ClientIpHash, _ipHasher.Hash(address), StringComparison.Ordinal));

    /// <summary>
    /// Writes the session when the response starts. Cookie changes never depend on the store: an
    /// abandoned session loses its cookie before the store is called, and a write that fails (or finds
    /// the session revoked) expires the cookie instead of leaving the old one in place. Each store call
    /// is handled on its own, so one failure does not skip the others.
    /// </summary>
    private async Task PersistAsync(WebSecurityContext security, LazyWebSession session)
    {
        var httpContext = security.HttpContext;
        var config = _config.Current.Security.Session;
        var cookieName = WebSessionCookies.SessionName(httpContext, config);
        var cancellationToken = CancellationToken.None; // the response is being written; finish the save

        if (session.Abandoned)
        {
            ExpireCookie(httpContext, cookieName);
            if (session.PreviousIdHash is { } abandonedPrevious)
                await TryDeleteAsync(httpContext, "Deleting the previous session", abandonedPrevious).ConfigureAwait(false);
            if (session.Loaded is { } loaded)
                await TryDeleteAsync(httpContext, "Deleting the session", loaded.IdHash).ConfigureAwait(false);
            return;
        }

        var now = _time.GetUtcNow();
        var touchDue = session.Loaded is not null && now - session.Loaded.LastSeenAt >= TimeSpan.FromSeconds(config.TouchIntervalSeconds);
        if (!session.Dirty && !touchDue)
        {
            if (session.PreviousIdHash is { } unusedPrevious)
                await TryDeleteAsync(httpContext, "Deleting the previous session", unusedPrevious).ConfigureAwait(false);
            if (session.ExpireCookie)
                ExpireCookie(httpContext, cookieName);
            return;
        }

        var record = BuildRecord(security, session, now, config);
        var saved = await TryStoreAsync(httpContext, "Saving the session", async () =>
        {
            if (session.Loaded is not null && string.Equals(session.Loaded.IdHash, record.IdHash, StringComparison.Ordinal))
                return await _store.UpdateAsync(record, cancellationToken).ConfigureAwait(false);
            // A re-issued id that continues a session (refresh, privilege change) is only saved
            // while that session still exists: revoked meanwhile, it stays ended.
            if (session.ContinuesPrevious && session.PreviousIdHash is { } continued
                && await _store.GetAsync(continued, cancellationToken).ConfigureAwait(false) is null)
                return false;
            await _store.SaveAsync(record, cancellationToken).ConfigureAwait(false);
            return true;
        }).ConfigureAwait(false);

        if (session.PreviousIdHash is { } previous)
            await TryDeleteAsync(httpContext, "Deleting the previous session", previous).ConfigureAwait(false);

        if (!saved)
        {
            // Revoked while the request ran, or the store failed: never leave a cookie for it.
            ExpireCookie(httpContext, cookieName);
            return;
        }

        // "Remember me" sessions survive a browser restart; others end with the browser session.
        if (session.IssueCookie)
            httpContext.Response.Cookies.Append(cookieName, session.Token!, WebSessionCookies.Options(httpContext, session.Persistent ? record.AbsoluteExpiresAt : null));
    }

    private static WebSessionRecord BuildRecord(WebSecurityContext security, LazyWebSession session, DateTimeOffset now, SessionConfig config)
    {
        var created = session.Created ?? now;
        var absolute = session.Loaded?.AbsoluteExpiresAt
            ?? (session.Persistent ? created.AddDays(config.PersistentAbsoluteTimeoutDays) : created.AddHours(config.AbsoluteTimeoutHours));
        var idle = session.Persistent ? now.AddDays(config.PersistentIdleTimeoutDays) : now.AddMinutes(config.IdleTimeoutMinutes);
        return new WebSessionRecord
        {
            IdHash = WebSessionTokens.Hash(session.Token!),
            CreatedAt = created,
            LastSeenAt = now,
            AbsoluteExpiresAt = absolute,
            ExpiresAt = idle < absolute ? idle : absolute,
            AuthStage = session.AuthStage,
            UserId = session.UserId,
            UserName = session.UserName,
            Groups = session.Groups,
            Permissions = session.Permissions,
            AuthenticationMethods = session.AuthenticationMethods,
            TenantId = session.TenantId,
            SecurityStamp = session.SecurityStamp,
            AuthenticatedAt = session.AuthenticatedAt,
            Persistent = session.Persistent,
            UserAgent = session.UserAgent ??= UserAgent(security.HttpContext),
            CsrfSecret = session.CsrfSecret ?? WebSessionTokens.NewSecret(),
            ClientIpHash = config.BindToClientIp ? WebSessionTokens.ClientIpHash(session.Token!, security.ClientIp) : null,
            Values = new Dictionary<string, string>(session.Values, StringComparer.Ordinal)
        };
    }

    private static void ExpireCookie(HttpContext httpContext, string cookieName) =>
        httpContext.Response.Cookies.Delete(cookieName, WebSessionCookies.Options(httpContext, null));

    private Task<bool> TryDeleteAsync(HttpContext httpContext, string what, string idHash) =>
        TryStoreAsync(httpContext, what, async () =>
        {
            await _store.DeleteAsync(idHash, CancellationToken.None).ConfigureAwait(false);
            return true;
        });

    private async Task<bool> TryStoreAsync(HttpContext httpContext, string what, Func<Task<bool>> action)
    {
        try
        {
            return await action().ConfigureAwait(false);
        }
        catch (Exception ex)
        {
            _context.Logger.Error($"{what} failed [{httpContext.TraceIdentifier}]: {ex.Message}", ex);
            return false;
        }
    }
}
