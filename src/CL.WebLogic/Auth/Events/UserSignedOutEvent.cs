using CodeLogic.Core.Events;

namespace CL.WebLogic.Auth.Events;

/// <summary>A user signed out (of all sessions when <paramref name="Everywhere"/>).</summary>
public sealed record UserSignedOutEvent(string UserId, bool Everywhere) : IEvent
{
    /// <summary>
    /// When the ended session was created (it stays the same while the session is renewed), so token issuers can
    /// tell which of the user's sign-ins ended; null when unknown or <see cref="Everywhere"/>.
    /// </summary>
    public DateTimeOffset? SessionCreatedAt { get; init; }
}
