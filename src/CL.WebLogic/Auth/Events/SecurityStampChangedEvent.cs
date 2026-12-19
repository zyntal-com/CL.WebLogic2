using CodeLogic.Core.Events;

namespace CL.WebLogic.Auth.Events;

/// <summary>
/// The security stamp of <paramref name="UserId"/> changed (password, e-mail, passkey or two-factor change): sessions
/// signed in before are no longer valid. Realtime connections of the user close; token issuers revoke their grants.
/// </summary>
public sealed record SecurityStampChangedEvent(string UserId) : IEvent;
