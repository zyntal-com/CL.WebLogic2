using CodeLogic.Core.Events;

namespace CL.WebLogic.Auth.Events;

/// <summary>
/// The account <paramref name="UserId"/>, whose e-mail address was never confirmed, was claimed by the person who proved
/// they own that address (a magic link or a password reset). Everything the earlier registrant set up (password, two-factor,
/// recovery codes, passkeys, external logins, API keys) was removed and every session ended. Published after
/// <see cref="SecurityStampChangedEvent"/>; use it to notify the owner, audit the take-over or clean up app data.
/// </summary>
public sealed record AccountClaimedEvent(string UserId) : IEvent;
