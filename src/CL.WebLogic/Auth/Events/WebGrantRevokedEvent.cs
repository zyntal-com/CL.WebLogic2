using CodeLogic.Core.Events;

namespace CL.WebLogic.Auth.Events;

/// <summary>
/// Tokens issued under grant <paramref name="GrantId"/> (an OAuth authorization of <paramref name="UserId"/>) were
/// revoked. Realtime connections opened with those tokens close.
/// </summary>
public sealed record WebGrantRevokedEvent(string GrantId, string? UserId) : IEvent;
