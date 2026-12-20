using CL.WebLogic.Auth.Events;
using CL.WebLogic.Auth.Users;

namespace CL.WebLogic.Auth.Accounts;

public sealed partial class WebAccountService
{
    /// <summary>
    /// Hands an account whose e-mail address was never confirmed to the person who just proved they own
    /// that address (a magic link or a password reset). Whoever registered it may have been someone
    /// else (account pre-hijacking), so everything they could have set up is removed: the password,
    /// two-factor and its recovery codes, passkeys, external-login links and API keys. The security
    /// stamp changes and every session of the user ends. Returns the confirmed user, without a password.
    /// </summary>
    internal async Task<WebUser> ClaimUnconfirmedAsync(WebUser user, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(user);
        var claimed = user with { EmailConfirmed = true, PasswordHash = null, TwoFactorSecret = null, SecurityStamp = WebUser.NewStamp() };
        await _users.UpdateAsync(claimed, cancellationToken).ConfigureAwait(false);
        await _sessions.DeleteForUserAsync(user.Id, cancellationToken).ConfigureAwait(false);

        foreach (var passkey in await _passkeys.ListAsync(user.Id, cancellationToken).ConfigureAwait(false))
        {
            if (await _passkeys.DeleteAsync(user.Id, passkey.CredentialId, cancellationToken).ConfigureAwait(false))
                _context.Events.Publish(new PasskeyChangedEvent(user.Id, passkey.CredentialId, Added: false));
        }
        await _recoveryCodes.ReplaceAsync(user.Id, [], cancellationToken).ConfigureAwait(false);
        if (user.TwoFactorEnabled)
            _context.Events.Publish(new TwoFactorChangedEvent(user.Id, Enabled: false));
        await RemoveExternalLoginsAsync(user.Id, cancellationToken).ConfigureAwait(false);
        await RevokeApiKeysAsync(user.Id, cancellationToken).ConfigureAwait(false);

        // Again after everything else: a request that ran meanwhile cannot leave a session behind.
        await _sessions.DeleteForUserAsync(user.Id, cancellationToken).ConfigureAwait(false);
        _context.Events.Publish(new SecurityStampChangedEvent(user.Id));
        _context.Events.Publish(new AccountClaimedEvent(user.Id));
        _context.Logger.Info($"Account {user.Id} was claimed through its unconfirmed e-mail address; its earlier credentials were removed.");
        return claimed;
    }

    private async Task RemoveExternalLoginsAsync(string userId, CancellationToken cancellationToken)
    {
        if (_users is not IWebUserExternalLoginStore links)
            return;
        try
        {
            await links.RemoveExternalLoginsAsync(userId, cancellationToken).ConfigureAwait(false);
        }
        catch (NotSupportedException)
        {
            _context.Logger.Warning($"{_users.GetType().Name} cannot remove all external logins of a user (IWebUserExternalLoginStore.RemoveExternalLoginsAsync); "
                + $"links made before account {userId} was claimed through its e-mail address were kept.");
        }
    }

    private async Task RevokeApiKeysAsync(string userId, CancellationToken cancellationToken)
    {
        if (_apiKeys is null)
            return;
        var now = _time.GetUtcNow();
        foreach (var key in await _apiKeys.ListAsync(userId, cancellationToken).ConfigureAwait(false))
        {
            if (key.RevokedAt is not null || !string.Equals(key.UserId, userId, StringComparison.Ordinal))
                continue;
            await _apiKeys.UpdateAsync(key with { RevokedAt = now }, cancellationToken).ConfigureAwait(false);
            _context.Events.Publish(new ApiKeyChangedEvent(key.Id, key.UserId, Revoked: true));
        }
    }
}
