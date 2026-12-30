using CL.WebLogic.Configuration.Services;
using CL.WebLogic.Hosting.Services;
using CL.WebLogic.Maintenance.Models;

namespace CL.WebLogic.Maintenance.Services;

/// <summary>
/// Turns maintenance mode on and off while the site runs. It is on when <c>Maintenance.Enabled</c> is set in the config
/// or when it was turned on here. Guard whatever calls this like any other admin action.
/// </summary>
public sealed class WebMaintenanceMode
{
    private readonly IWebMaintenanceStore _store;
    private readonly WebLogicConfigHolder _config;
    private readonly IWebLogicContext _context;
    private readonly TimeProvider _time;
    private WebMaintenanceState? _lastRead;
    private int _storeFailing;

    /// <summary>Creates the switch.</summary>
    public WebMaintenanceMode(IWebMaintenanceStore store, WebLogicConfigHolder config, IWebLogicContext context, TimeProvider? time = null)
    {
        _store = store ?? throw new ArgumentNullException(nameof(store));
        _config = config ?? throw new ArgumentNullException(nameof(config));
        _context = context ?? throw new ArgumentNullException(nameof(context));
        _time = time ?? TimeProvider.System;
    }

    /// <summary>
    /// The state while maintenance mode is on, else null. When the store fails, the error is logged and the state it
    /// last gave this process stands (off when it never answered), with the config setting applied as usual.
    /// </summary>
    public async ValueTask<WebMaintenanceState?> GetAsync(CancellationToken cancellationToken)
    {
        if (await ReadStoreAsync(cancellationToken).ConfigureAwait(false) is { } state)
            return state;
        var config = _config.Current.Maintenance;
        return config.Enabled ? new WebMaintenanceState(null, TimeSpan.FromSeconds(config.RetryAfterSeconds)) : null;
    }

    /// <summary>Turns maintenance mode on; <paramref name="retryAfter"/> null uses <c>Maintenance.RetryAfterSeconds</c>.</summary>
    public async Task TurnOnAsync(TimeSpan? retryAfter, CancellationToken cancellationToken)
    {
        if (retryAfter is { } wait && wait < TimeSpan.FromSeconds(1))
            throw new ArgumentOutOfRangeException(nameof(retryAfter), "Retry-After is at least a second.");
        var state = new WebMaintenanceState(_time.GetUtcNow(), retryAfter ?? TimeSpan.FromSeconds(_config.Current.Maintenance.RetryAfterSeconds));
        await _store.SaveAsync(state, cancellationToken).ConfigureAwait(false);
        Volatile.Write(ref _lastRead, state);
        _context.Logger.Warning("Maintenance mode turned on.");
    }

    /// <summary>Turns off what <see cref="TurnOnAsync"/> turned on. <c>Maintenance.Enabled</c> in the config still applies.</summary>
    public async Task TurnOffAsync(CancellationToken cancellationToken)
    {
        await _store.SaveAsync(null, cancellationToken).ConfigureAwait(false);
        Volatile.Write(ref _lastRead, null);
        _context.Logger.Info(_config.Current.Maintenance.Enabled
            ? "Maintenance mode was switched off, but Maintenance.Enabled in the config keeps it on."
            : "Maintenance mode turned off.");
    }

    private async ValueTask<WebMaintenanceState?> ReadStoreAsync(CancellationToken cancellationToken)
    {
        try
        {
            var state = await _store.GetAsync(cancellationToken).ConfigureAwait(false);
            Volatile.Write(ref _lastRead, state);
            Volatile.Write(ref _storeFailing, 0);
            return state;
        }
        catch (Exception ex) when (!cancellationToken.IsCancellationRequested)
        {
            // Once per outage, not once per request.
            if (Interlocked.Exchange(ref _storeFailing, 1) == 0)
                _context.Logger.Error("The maintenance store failed; the last state it gave stands until it answers again.", ex);
            return Volatile.Read(ref _lastRead);
        }
    }
}
