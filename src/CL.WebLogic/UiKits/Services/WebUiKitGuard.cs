using CL.WebLogic.Hosting.Services;
using CL.WebLogic.Theming.Services;
using Microsoft.Extensions.Hosting;

namespace CL.WebLogic.UiKits.Services;

/// <summary>
/// Stops startup when an application's kit is not valid or the configured kit does not exist. Runs after the plugins
/// have registered theirs. A stylesheet or script that is missing from the theme is logged: a theme can still be synced.
/// </summary>
public sealed class WebUiKitGuard : IHostedService
{
    private readonly WebUiKitRegistry _registry;
    private readonly ThemeAssetResolver _assets;
    private readonly WebContributedAssets _contributed;
    private readonly IWebLogicContext _context;

    /// <summary>Creates the guard.</summary>
    public WebUiKitGuard(WebUiKitRegistry registry, ThemeAssetResolver assets, WebContributedAssets contributed, IWebLogicContext context)
    {
        _registry = registry ?? throw new ArgumentNullException(nameof(registry));
        _assets = assets ?? throw new ArgumentNullException(nameof(assets));
        _contributed = contributed ?? throw new ArgumentNullException(nameof(contributed));
        _context = context ?? throw new ArgumentNullException(nameof(context));
    }

    /// <inheritdoc/>
    public Task StartAsync(CancellationToken cancellationToken)
    {
        if (_registry.Problem is { } problem)
            throw new InvalidOperationException(problem);
        var kit = _registry.Current;
        foreach (var path in kit.Styles.Concat(kit.Scripts.Select(s => s.Path)).Where(p => !Exists(p)))
            _context.Logger.Error($"UI kit '{kit.Name}' ({kit.Source}) needs the asset '{path}', which does not exist.");
        return Task.CompletedTask;
    }

    /// <inheritdoc/>
    public Task StopAsync(CancellationToken cancellationToken) => Task.CompletedTask;

    private bool Exists(string path)
    {
        var colon = path.IndexOf(':', StringComparison.Ordinal);
        return colon < 0
            ? _assets.TryResolve(path, out _)
            : _contributed.TryGet(path[..colon], path[(colon + 1)..], out _) || _assets.TryResolve($"plugins/{path[..colon]}/{path[(colon + 1)..]}", out _);
    }
}
