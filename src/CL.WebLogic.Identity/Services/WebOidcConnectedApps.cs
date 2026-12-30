using CL.WebLogic.Identity.Models;
using CL.WebLogic.Identity.Stores;

namespace CL.WebLogic.Identity.Services;

/// <summary>
/// The apps connected to a user's account, for a "Connected apps" page. Pass the signed-in user's id
/// (<c>request.Identity.UserId</c>), never one from the request.
/// </summary>
public sealed class WebOidcConnectedApps
{
    private readonly IWebOidcGrantStore _store;
    private readonly WebOidcTokenService _tokens;
    private readonly WebOidcClients _clients;
    private readonly WebIdentityProviderOptions _options;
    private readonly TimeProvider _time;

    /// <summary>Creates the service.</summary>
    public WebOidcConnectedApps(IWebOidcGrantStore store, WebOidcTokenService tokens, WebOidcClients clients, WebIdentityProviderOptions options, TimeProvider? time = null)
    {
        _store = store ?? throw new ArgumentNullException(nameof(store));
        _tokens = tokens ?? throw new ArgumentNullException(nameof(tokens));
        _clients = clients ?? throw new ArgumentNullException(nameof(clients));
        _options = options ?? throw new ArgumentNullException(nameof(options));
        _time = time ?? TimeProvider.System;
    }

    /// <summary>The user's connected apps, newest first.</summary>
    public async Task<IReadOnlyList<WebOidcConnectedApp>> ListAsync(string userId, CancellationToken cancellationToken)
    {
        ArgumentException.ThrowIfNullOrEmpty(userId);
        var now = _time.GetUtcNow();
        var found = (await _store.FindConsentsByUserAsync(userId, cancellationToken).ConfigureAwait(false))
            .Select(c => (c.ClientId, c.Scopes, At: c.GrantedAt))
            .Concat((await _store.FindGrantsByUserAsync(userId, cancellationToken).ConfigureAwait(false))
                .Where(g => g.IsActive(now)).Select(g => (g.ClientId, g.Scopes, At: g.CreatedAt)));

        var apps = new List<WebOidcConnectedApp>();
        foreach (var app in found.GroupBy(f => f.ClientId, StringComparer.Ordinal))
        {
            var client = await _clients.FindAnyAsync(app.Key, cancellationToken).ConfigureAwait(false);
            var scopes = app.SelectMany(f => f.Scopes).Distinct(StringComparer.Ordinal).ToList();
            apps.Add(new WebOidcConnectedApp
            {
                ClientId = app.Key,
                Name = client?.Name ?? app.Key,
                Scopes = scopes,
                Permissions = [.. scopes.Select(s => _options.FindScope(s)?.Description ?? s)],
                LastAuthorizedAt = app.Max(f => f.At)
            });
        }
        return [.. apps.OrderByDescending(a => a.LastAuthorizedAt)];
    }

    /// <summary>
    /// Disconnects the app from the user: every grant is revoked (its refresh and opaque tokens stop at once) and the
    /// approval is forgotten, so it must ask again (a client with <c>RequireConsent = false</c> does not ask: it can
    /// be authorized again while the user is signed in). A JWT access token an API checks on its own lives until it expires.
    /// False when the user had no such app.
    /// </summary>
    public async Task<bool> RevokeAsync(string userId, string clientId, CancellationToken cancellationToken)
    {
        ArgumentException.ThrowIfNullOrEmpty(userId);
        ArgumentException.ThrowIfNullOrEmpty(clientId);
        var found = false;
        if (await _store.FindConsentAsync(userId, clientId, cancellationToken).ConfigureAwait(false) is not null)
        {
            // The approval goes first, so no new grant is made without asking while the old ones are revoked.
            await _store.DeleteConsentAsync(userId, clientId, cancellationToken).ConfigureAwait(false);
            found = true;
        }
        foreach (var grant in await _store.FindGrantsByUserAsync(userId, cancellationToken).ConfigureAwait(false))
        {
            if (string.Equals(grant.ClientId, clientId, StringComparison.Ordinal))
                found |= await _tokens.RevokeGrantAsync(grant.Id, cancellationToken).ConfigureAwait(false);
        }
        return found;
    }
}
