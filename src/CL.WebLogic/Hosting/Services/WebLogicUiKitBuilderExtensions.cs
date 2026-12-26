using System.Reflection;
using CL.WebLogic.UiKits.Services;
using Microsoft.Extensions.DependencyInjection;

namespace CL.WebLogic.Hosting.Services;

/// <summary>UI kits on <see cref="WebLogicBuilder"/>. Choose one with <c>UiKit</c> in the configuration, or per form with <c>{form:id kit="name"}</c>.</summary>
public static class WebLogicUiKitBuilderExtensions
{
    /// <summary>Adds a kit file (<c>*.uikit.json</c>), relative to the application's folder. A kit that is not valid stops startup.</summary>
    public static WebLogicBuilder AddUiKit(this WebLogicBuilder builder, string path) => AddUiKit(builder, WebUiKitSource.File(path));

    /// <summary>Adds a kit embedded in <paramref name="assembly"/>.</summary>
    public static WebLogicBuilder AddUiKit(this WebLogicBuilder builder, Assembly assembly, string resourceName) =>
        AddUiKit(builder, WebUiKitSource.Resource(assembly, resourceName));

    /// <summary>Adds a kit.</summary>
    public static WebLogicBuilder AddUiKit(this WebLogicBuilder builder, WebUiKitSource source)
    {
        ArgumentNullException.ThrowIfNull(builder);
        ArgumentNullException.ThrowIfNull(source);
        builder.Services.AddSingleton(source);
        return builder;
    }

    /// <summary>Adds code for what a kit file cannot express (see <see cref="IWebUiKitHandler"/>).</summary>
    public static WebLogicBuilder AddUiKitHandler<THandler>(this WebLogicBuilder builder) where THandler : class, IWebUiKitHandler
    {
        ArgumentNullException.ThrowIfNull(builder);
        builder.Services.AddSingleton<IWebUiKitHandler, THandler>();
        return builder;
    }
}
