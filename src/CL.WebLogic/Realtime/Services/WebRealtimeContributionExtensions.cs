using System.ComponentModel;
using CL.WebLogic.Realtime.Models;
using CL.WebLogic.Routing.Services;
using CodeLogic.Core.Events;
using Microsoft.Extensions.DependencyInjection;

namespace CL.WebLogic.Realtime.Services;

/// <summary>Event bridges from contributors and plugins (removed with the contribution).</summary>
public static class WebRealtimeContributionExtensions
{
    /// <summary>Publishes every <typeparamref name="TEvent"/> to realtime clients (every tenant) while the contribution is registered.</summary>
    [EditorBrowsable(EditorBrowsableState.Never)]
    public static void BridgeEvent<TEvent>(this WebContributionBuilder builder, string type, Func<TEvent, WebRealtimeAudience> audience, Func<TEvent, object?> data, Func<TEvent, string?>? channel)
        where TEvent : IEvent =>
        BridgeEvent(builder, type, audience, data, channel, null);

    /// <summary>
    /// Publishes every <typeparamref name="TEvent"/> to realtime clients while the contribution is registered; with
    /// <paramref name="tenant"/>, only to the tenant it returns (see <see cref="WebRealtimeBridge.Register{TEvent}(string, Func{TEvent, WebRealtimeAudience}, Func{TEvent, object?}, Func{TEvent, string?}?, Func{TEvent, string?}?)"/>).
    /// </summary>
    public static void BridgeEvent<TEvent>(this WebContributionBuilder builder, string type, Func<TEvent, WebRealtimeAudience> audience, Func<TEvent, object?> data, Func<TEvent, string?>? channel = null,
        Func<TEvent, string?>? tenant = null)
        where TEvent : IEvent
    {
        ArgumentNullException.ThrowIfNull(builder);
        var bridge = builder.Services.GetRequiredService<WebRealtimeBridge>();
        IDisposable? subscription = null;
        builder.OnCommit(() => subscription = bridge.Register(type, audience, data, channel, tenant));
        builder.OnRemove(() =>
        {
            subscription?.Dispose();
            return ValueTask.CompletedTask;
        });
    }
}
