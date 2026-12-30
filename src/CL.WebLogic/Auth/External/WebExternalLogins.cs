using CL.WebLogic.Auth.Accounts;
using CL.WebLogic.Auth.Events;
using CL.WebLogic.Auth.Passkeys;
using CL.WebLogic.Auth.Users;
using CL.WebLogic.Configuration.Services;
using CL.WebLogic.Hosting.Services;
using CodeLogic.Core.Results;

namespace CL.WebLogic.Auth.External;

/// <summary>
/// The external logins of a signed-in user: list them and unlink them without locking the user out. Pass the user you
/// read from the session (<c>request.Auth.GetCurrentUserAsync()</c>), never an id from the request.
/// </summary>
public sealed class WebExternalLogins
{
    private readonly IWebUserStore _users;
    private readonly IWebPasskeyStore _passkeys;
    private readonly WebExternalLoginFlow _flow;
    private readonly WebLogicConfigHolder _config;
    private readonly IWebLogicContext? _context;

    /// <summary>Creates the service.</summary>
    public WebExternalLogins(IWebUserStore users, IWebPasskeyStore passkeys, WebExternalLoginFlow flow, WebLogicConfigHolder config,
        IWebLogicContext? context = null)
    {
        _context = context;
        _users = users ?? throw new ArgumentNullException(nameof(users));
        _passkeys = passkeys ?? throw new ArgumentNullException(nameof(passkeys));
        _flow = flow ?? throw new ArgumentNullException(nameof(flow));
        _config = config ?? throw new ArgumentNullException(nameof(config));
    }

    /// <summary>
    /// The user's external logins, one per provider; empty when the user store cannot link any. Needs
    /// <see cref="IWebUserExternalLoginStore.ListExternalLoginsAsync"/>.
    /// </summary>
    public async Task<IReadOnlyList<WebConnectedLogin>> ListAsync(WebUser user, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(user);
        if (_users is not IWebUserExternalLoginStore links)
            return [];
        var providers = (await links.ListExternalLoginsAsync(user.Id, cancellationToken).ConfigureAwait(false))
            .Select(l => l.Provider).Distinct(StringComparer.OrdinalIgnoreCase).ToList();
        var otherwise = await HasOwnCredentialAsync(user, cancellationToken).ConfigureAwait(false);
        return [.. providers.Select(provider => new WebConnectedLogin(
            provider,
            Registered(provider)?.DisplayName ?? provider,
            otherwise || HasOtherProvider(providers, provider)))];
    }

    /// <summary>
    /// Unlinks the user's login at <paramref name="provider"/>. Fails with <c>weblogic.auth.last_sign_in_method</c>
    /// when the user would be left without a password, a passkey or another registered provider, also when two
    /// removals run at once; pass <paramref name="allowLast"/> when your site has another way in (e-mailed links).
    /// The security stamp changes, so the user's sessions end at their next check: keep the current one with
    /// <c>request.Auth.RefreshAsync</c>, after reading the user with <c>request.Auth.GetCurrentUserAsync</c>.
    /// </summary>
    public async Task<Result> RemoveAsync(WebUser user, string provider, bool allowLast, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(user);
        var logins = await ListAsync(user, cancellationToken).ConfigureAwait(false);
        var login = logins.FirstOrDefault(l => string.Equals(l.Provider, provider, StringComparison.OrdinalIgnoreCase));
        if (login is null)
            return Result.Failure(Error.NotFound(WebAuthErrorCodes.ExternalLoginNotFound, "That account is not linked."));
        if (!login.CanRemove && !allowLast)
            return LastWay();

        var links = (IWebUserExternalLoginStore)_users; // something was listed, so it can link
        var removing = (await links.ListExternalLoginsAsync(user.Id, cancellationToken).ConfigureAwait(false))
            .Where(l => string.Equals(l.Provider, login.Provider, StringComparison.OrdinalIgnoreCase)).ToList();
        var unlinked = await _flow.UnlinkAsync(user, login.Provider, cancellationToken).ConfigureAwait(false);
        if (unlinked.IsFailure)
            return unlinked;

        // From here on the request going away must not leave the work half done.
        if (await _users.FindByIdAsync(user.Id, CancellationToken.None).ConfigureAwait(false) is not { } current)
            return Result.Success();
        // Another removal may have run since the list was read, so look again and put the link back if it was the last.
        if (!allowLast && !await HasWayInAsync(current, links).ConfigureAwait(false))
        {
            foreach (var link in removing)
            {
                await links.AddExternalLoginAsync(user.Id, link.Provider, link.ProviderKey, CancellationToken.None).ConfigureAwait(false);
                _context?.Events.Publish(new ExternalLoginChangedEvent(user.Id, link.Provider, Linked: true));
            }
            return LastWay();
        }
        await _users.UpdateAsync(current with { SecurityStamp = WebUser.NewStamp() }, CancellationToken.None).ConfigureAwait(false);
        _context?.Events.Publish(new SecurityStampChangedEvent(user.Id));
        return Result.Success();

        static Result LastWay() =>
            Result.Failure(Error.Conflict(WebAuthErrorCodes.LastSignInMethod, "Set a password or add a passkey first: this is your only way to sign in."));
    }

    private async Task<bool> HasWayInAsync(WebUser user, IWebUserExternalLoginStore links) =>
        await HasOwnCredentialAsync(user, CancellationToken.None).ConfigureAwait(false)
        || (await links.ListExternalLoginsAsync(user.Id, CancellationToken.None).ConfigureAwait(false)).Any(l => Registered(l.Provider) is not null);

    private IWebExternalLoginProvider? Registered(string provider) =>
        _flow.Providers.FirstOrDefault(p => string.Equals(p.Name, provider, StringComparison.OrdinalIgnoreCase));

    // A link to a provider the site no longer offers is no way in.
    private bool HasOtherProvider(IReadOnlyList<string> linked, string provider) =>
        linked.Any(other => !string.Equals(other, provider, StringComparison.OrdinalIgnoreCase) && Registered(other) is not null);

    private async Task<bool> HasOwnCredentialAsync(WebUser user, CancellationToken cancellationToken) =>
        user.PasswordHash is not null
        || (_config.Current.Auth.Passkeys.Enabled && (await _passkeys.ListAsync(user.Id, cancellationToken).ConfigureAwait(false)).Count > 0);
}
