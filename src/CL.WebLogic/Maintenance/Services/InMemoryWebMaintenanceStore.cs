using CL.WebLogic.Maintenance.Models;
using CL.WebLogic.Security.Services;

namespace CL.WebLogic.Maintenance.Services;

/// <summary>The default: the switch of this process.</summary>
public sealed class InMemoryWebMaintenanceStore : IWebMaintenanceStore, IWebNodeLocalStore, IWebWarnOnFirstSave
{
    private WebMaintenanceState? _state;
    private Action? _firstSave;

    Action? IWebWarnOnFirstSave.FirstSave
    {
        set => _firstSave = value;
    }

    /// <inheritdoc/>
    public ValueTask<WebMaintenanceState?> GetAsync(CancellationToken cancellationToken) => ValueTask.FromResult(Volatile.Read(ref _state));

    /// <inheritdoc/>
    public Task SaveAsync(WebMaintenanceState? state, CancellationToken cancellationToken)
    {
        Interlocked.Exchange(ref _firstSave, null)?.Invoke();
        Volatile.Write(ref _state, state);
        return Task.CompletedTask;
    }
}
