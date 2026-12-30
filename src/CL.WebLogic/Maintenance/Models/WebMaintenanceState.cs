namespace CL.WebLogic.Maintenance.Models;

/// <summary>Maintenance mode is on.</summary>
/// <param name="Since">When it was turned on; null when the config turned it on.</param>
/// <param name="RetryAfter">What clients are told to wait.</param>
public sealed record WebMaintenanceState(DateTimeOffset? Since, TimeSpan RetryAfter);
