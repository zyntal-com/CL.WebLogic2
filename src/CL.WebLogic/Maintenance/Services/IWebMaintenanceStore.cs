using CL.WebLogic.Maintenance.Models;

namespace CL.WebLogic.Maintenance.Services;

/// <summary>
/// Keeps the switch <see cref="WebMaintenanceMode"/> sets. The default keeps it in memory: it is off again after a
/// restart and every node of a cluster has its own. Register your own (<c>web.UseMaintenanceStore&lt;T&gt;()</c>) to
/// keep it or share it. It is read on every request, so keep <see cref="GetAsync"/> cheap (cache for a few seconds).
/// </summary>
public interface IWebMaintenanceStore
{
    /// <summary>The state while maintenance mode is on, else null.</summary>
    ValueTask<WebMaintenanceState?> GetAsync(CancellationToken cancellationToken);

    /// <summary>Saves the state; null turns maintenance mode off.</summary>
    Task SaveAsync(WebMaintenanceState? state, CancellationToken cancellationToken);
}
