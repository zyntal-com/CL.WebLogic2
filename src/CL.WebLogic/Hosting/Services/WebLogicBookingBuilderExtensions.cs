using CL.WebLogic.Booking.Models;
using CL.WebLogic.Booking.Services;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;

namespace CL.WebLogic.Hosting.Services;

/// <summary>Holding and booking times on <see cref="WebLogicBuilder"/>.</summary>
public static class WebLogicBookingBuilderExtensions
{
    /// <summary>
    /// Adds <see cref="WebBookings"/>, kept in memory until <see cref="UseBookingStore{TStore}"/> says otherwise. A site
    /// that does not call this has no booking store, so nothing is asked of it in a cluster.
    /// </summary>
    public static WebLogicBuilder AddBookings(this WebLogicBuilder builder, WebBookingLimits? limits = null)
    {
        ArgumentNullException.ThrowIfNull(builder);
        limits?.Validate();
        if (limits is not null)
            builder.Services.Replace(ServiceDescriptor.Singleton(limits));
        builder.Services.TryAddSingleton(new WebBookingLimits());
        builder.Services.TryAddSingleton(TimeProvider.System);
        builder.Services.TryAddSingleton<IWebBookingStore, InMemoryBookingStore>();
        builder.Services.TryAddSingleton<WebBookings>();
        return builder;
    }

    /// <summary>Keeps holds and bookings in the app's store (adds bookings when <see cref="AddBookings"/> was not called).</summary>
    public static WebLogicBuilder UseBookingStore<TStore>(this WebLogicBuilder builder) where TStore : class, IWebBookingStore
    {
        builder.AddBookings();
        builder.Services.TryAddSingleton<TStore>();
        builder.Services.Replace(ServiceDescriptor.Singleton<IWebBookingStore>(services => services.GetRequiredService<TStore>()));
        return builder;
    }
}
