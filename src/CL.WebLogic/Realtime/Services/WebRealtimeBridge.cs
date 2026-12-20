using System.ComponentModel;
using CL.WebLogic.Hosting.Services;
using CL.WebLogic.Realtime.Models;
using CodeLogic.Core.Events;

namespace CL.WebLogic.Realtime.Services;

/// <summary>
/// Forwards CodeLogic events to realtime clients. The data mapping is explicit so events never
/// leak fields by accident; the audience decides who receives each message.
/// </summary>
public sealed class WebRealtimeBridge
{
    private readonly WebRealtimeHub _hub;
    private readonly IWebLogicContext _context;

    /// <summary>Creates the bridge.</summary>
    public WebRealtimeBridge(WebRealtimeHub hub, IWebLogicContext context)
    {
        _hub = hub ?? throw new ArgumentNullException(nameof(hub));
        _context = context ?? throw new ArgumentNullException(nameof(context));
    }

    /// <summary>Publishes every <typeparamref name="TEvent"/> as <paramref name="type"/> to every tenant; dispose the result to stop.</summary>
    [EditorBrowsable(EditorBrowsableState.Never)]
    public IDisposable Register<TEvent>(string type, Func<TEvent, WebRealtimeAudience> audience, Func<TEvent, object?> data, Func<TEvent, string?>? channel)
        where TEvent : IEvent =>
        Register(type, audience, data, channel, null);

    /// <summary>
    /// Publishes every <typeparamref name="TEvent"/> as <paramref name="type"/>; dispose the result to stop. With
    /// <paramref name="tenant"/>, an event for which it returns a tenant id only reaches that tenant's connections
    /// (<see cref="WebRealtimeHub.PublishToTenantAsync"/>): <c>Group("admins")</c> then means that tenant's admins. Without
    /// it, or when it returns null, the message goes to every tenant, so multi-tenant apps should always give one for
    /// tenant data.
    /// </summary>
    public IDisposable Register<TEvent>(string type, Func<TEvent, WebRealtimeAudience> audience, Func<TEvent, object?> data, Func<TEvent, string?>? channel = null,
        Func<TEvent, string?>? tenant = null)
        where TEvent : IEvent
    {
        ArgumentNullException.ThrowIfNull(audience);
        ArgumentNullException.ThrowIfNull(data);
        if (!WebRealtimeHub.IsValidName(type))
            throw new ArgumentException($"Realtime type '{type}' must match ^[\\w.:-]{{1,100}}$.", nameof(type));

        return _context.Events.SubscribeAsync<TEvent>(async e =>
        {
            try
            {
                var tenantId = tenant?.Invoke(e);
                await (string.IsNullOrEmpty(tenantId)
                    ? _hub.PublishAsync(type, data(e), audience(e), channel?.Invoke(e))
                    : _hub.PublishToTenantAsync(tenantId, type, data(e), audience(e), channel?.Invoke(e))).ConfigureAwait(false);
            }
            catch (Exception ex)
            {
                _context.Logger.Error($"Realtime bridge for {typeof(TEvent).Name} failed: {ex.Message}", ex);
            }
        });
    }
}
