using CL.WebLogic.Routing.Services;
using Microsoft.Extensions.DependencyInjection;

namespace CL.WebLogic.UiKits.Services;

/// <summary>UI kits from contributors and plugins (the startup equivalents are <c>web.AddUiKit(…)</c> and <c>web.AddUiKitHandler&lt;T&gt;()</c>).</summary>
public static class WebUiKitContributionExtensions
{
    /// <summary>
    /// Registers a kit, removed again with the contribution. A kit that is not valid, or a name that is already used,
    /// fails the contribution. It may extend a kit that is already registered.
    /// </summary>
    /// <returns>The kit's name.</returns>
    public static string MapUiKit(this WebContributionBuilder builder, WebUiKitSource source)
    {
        ArgumentNullException.ThrowIfNull(builder);
        ArgumentNullException.ThrowIfNull(source);
        var document = source.Read();
        var registry = builder.Services.GetRequiredService<WebUiKitRegistry>();
        builder.OnCommit(() => registry.Add(document, builder.Contributor));
        RemoveWith(builder, registry);
        return document.Name;
    }

    /// <summary>Registers a handler for a kit this contributor registered with <see cref="MapUiKit"/>.</summary>
    public static void MapUiKitHandler(this WebContributionBuilder builder, IWebUiKitHandler handler)
    {
        ArgumentNullException.ThrowIfNull(builder);
        ArgumentNullException.ThrowIfNull(handler);
        var registry = builder.Services.GetRequiredService<WebUiKitRegistry>();
        builder.OnCommit(() => registry.AddHandler(handler, builder.Contributor));
        RemoveWith(builder, registry);
    }

    private static void RemoveWith(WebContributionBuilder builder, WebUiKitRegistry registry) =>
        builder.OnRemove(() =>
        {
            registry.Remove(builder.Contributor);
            return ValueTask.CompletedTask;
        });
}
