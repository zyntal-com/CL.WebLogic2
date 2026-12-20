using System.Text;
using CL.WebLogic.Auth.Events;
using CL.WebLogic.Hosting.Services;
using CL.WebLogic.Identity.Models;
using CL.WebLogic.Identity.Stores;
using CL.WebLogic.Outbound.Models;
using CL.WebLogic.Outbound.Services;
using Microsoft.Extensions.Hosting;

namespace CL.WebLogic.Identity.Services;

/// <summary>
/// Keeps grants in step with the site's accounts: signing out sends back-channel logout tokens (and ends the
/// sign-in's grants without <c>offline_access</c>); a changed security stamp or a deleted account revokes every grant
/// of the user. Also purges expired records every five minutes.
/// </summary>
public sealed class WebIdentityProviderBackgroundService : BackgroundService
{
    private readonly WebIdentityProviderOptions _options;
    private readonly IWebOidcGrantStore _store;
    private readonly WebOidcClients _clients;
    private readonly WebOidcTokenService _tokens;
    private readonly WebOidcEndpoints _endpoints;
    private readonly IWebOutboundSender _sender;
    private readonly IWebLogicContext _context;
    private readonly TimeProvider _time;
    private readonly List<IDisposable> _subscriptions = [];
    private readonly List<Task> _running = [];

    /// <summary>Creates the service.</summary>
    public WebIdentityProviderBackgroundService(WebIdentityProviderOptions options, IWebOidcGrantStore store, WebOidcClients clients, WebOidcTokenService tokens, WebOidcEndpoints endpoints,
        IWebOutboundSender sender, IWebLogicContext context, TimeProvider? time = null)
    {
        _options = options ?? throw new ArgumentNullException(nameof(options));
        _clients = clients ?? throw new ArgumentNullException(nameof(clients));
        _store = store ?? throw new ArgumentNullException(nameof(store));
        _tokens = tokens ?? throw new ArgumentNullException(nameof(tokens));
        _endpoints = endpoints ?? throw new ArgumentNullException(nameof(endpoints));
        _sender = sender ?? throw new ArgumentNullException(nameof(sender));
        _context = context ?? throw new ArgumentNullException(nameof(context));
        _time = time ?? TimeProvider.System;
    }

    /// <inheritdoc/>
    public override Task StartAsync(CancellationToken cancellationToken)
    {
        // Fail at startup, not on the first sign-in: the issuer is PublicBaseUrl.
        if (!_endpoints.HasIssuerResolver)
            _ = _endpoints.Issuer;
        _subscriptions.Add(_context.Events.Subscribe<UserSignedOutEvent>(e => Track(SignedOutAsync(e))));
        _subscriptions.Add(_context.Events.Subscribe<SecurityStampChangedEvent>(e => Track(RevokeUserAsync(e.UserId, deleted: false))));
        _subscriptions.Add(_context.Events.Subscribe<UserDeletedEvent>(e => Track(RevokeUserAsync(e.UserId, deleted: true))));
        return base.StartAsync(cancellationToken);
    }

    /// <inheritdoc/>
    public override async Task StopAsync(CancellationToken cancellationToken)
    {
        foreach (var subscription in _subscriptions)
            subscription.Dispose();
        _subscriptions.Clear();
        Task[] running;
        lock (_running)
            running = [.. _running];
        await Task.WhenAll(running).WaitAsync(cancellationToken).ConfigureAwait(false);
        await base.StopAsync(cancellationToken).ConfigureAwait(false);
    }

    /// <inheritdoc/>
    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        using var timer = new PeriodicTimer(TimeSpan.FromMinutes(5), _time);
        try
        {
            while (await timer.WaitForNextTickAsync(stoppingToken).ConfigureAwait(false))
            {
                try
                {
                    await _store.PurgeExpiredAsync(_time.GetUtcNow(), stoppingToken).ConfigureAwait(false);
                }
                // A failing or timed-out store must not end the service (and with it the host): try again next round.
                catch (Exception ex) when (ex is not OperationCanceledException || !stoppingToken.IsCancellationRequested)
                {
                    _context.Logger.Warning($"Identity provider purge failed: {ex.Message}");
                }
            }
        }
        catch (OperationCanceledException) when (stoppingToken.IsCancellationRequested)
        {
            // Shutting down.
        }
    }

    /// <summary>Handles a sign-out: back-channel logout to the apps of that sign-in (all of them when everywhere).</summary>
    internal async Task SignedOutAsync(UserSignedOutEvent signedOut)
    {
        var now = _time.GetUtcNow();
        var grants = (await _store.FindGrantsByUserAsync(signedOut.UserId, CancellationToken.None).ConfigureAwait(false))
            .Where(g => g.IsActive(now)).ToList();
        if (!signedOut.Everywhere)
        {
            if (signedOut.SessionCreatedAt is not { } created)
                return;
            // A sign-in's id depends on the issuer of the client's tenant.
            var matching = new List<WebOidcGrant>();
            foreach (var grant in grants)
            {
                var tenant = (await _clients.FindAnyAsync(grant.ClientId, CancellationToken.None).ConfigureAwait(false))?.TenantId;
                if (grant.SessionId == WebOidcCrypto.SessionId(_endpoints.IssuerFor(tenant), signedOut.UserId, created))
                    matching.Add(grant);
            }
            grants = matching;
        }
        await NotifyAsync(grants).ConfigureAwait(false);
        foreach (var grant in grants.Where(g => !g.Scopes.Contains("offline_access", StringComparer.Ordinal)))
            await _tokens.RevokeGrantAsync(grant.Id, CancellationToken.None).ConfigureAwait(false);
    }

    /// <summary>Revokes every grant of the user (password, e-mail, passkey or two-factor change; account deleted).</summary>
    internal async Task RevokeUserAsync(string userId, bool deleted)
    {
        var now = _time.GetUtcNow();
        var grants = (await _store.FindGrantsByUserAsync(userId, CancellationToken.None).ConfigureAwait(false)).Where(g => g.IsActive(now)).ToList();
        await NotifyAsync(grants).ConfigureAwait(false);
        foreach (var grant in grants)
            await _tokens.RevokeGrantAsync(grant.Id, CancellationToken.None).ConfigureAwait(false);
        if (deleted)
        {
            foreach (var consent in await _store.FindConsentsByUserAsync(userId, CancellationToken.None).ConfigureAwait(false))
                await _store.DeleteConsentAsync(userId, consent.ClientId, CancellationToken.None).ConfigureAwait(false);
        }
    }

    // One logout token per app and sign-in.
    private async Task NotifyAsync(IEnumerable<WebOidcGrant> grants)
    {
        foreach (var group in grants.GroupBy(g => (g.ClientId, g.SessionId)))
        {
            if (await _clients.FindAnyAsync(group.Key.ClientId, CancellationToken.None).ConfigureAwait(false) is not { BackChannelLogoutUri: { } uri } client
                || (client.BackChannelLogoutSessionRequired && group.Key.SessionId is null))
                continue;
            var token = await _tokens.CreateLogoutTokenAsync(client, group.First(), CancellationToken.None).ConfigureAwait(false);
            _sender.Enqueue(new WebOutboundMessage
            {
                Url = new Uri(uri),
                Body = Encoding.UTF8.GetBytes("logout_token=" + Uri.EscapeDataString(token)),
                ContentType = "application/x-www-form-urlencoded",
                Purpose = "backchannel-logout"
            });
        }
    }

    private void Track(Task task)
    {
        lock (_running)
        {
            _running.RemoveAll(t => t.IsCompleted);
            _running.Add(task);
        }
        _ = task.ContinueWith(t => _context.Logger.Error($"OIDC: keeping grants in step with an account change failed: {t.Exception!.GetBaseException().Message}"),
            CancellationToken.None, TaskContinuationOptions.OnlyOnFaulted, TaskScheduler.Default);
    }
}
