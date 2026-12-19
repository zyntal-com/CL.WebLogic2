using System.Text;
using CL.WebLogic.Configuration.Services;
using CL.WebLogic.Results;
using CL.WebLogic.Routing;
using CL.WebLogic.Routing.Models;
using CL.WebLogic.Routing.Services;

namespace CL.WebLogic.Performance.Services;

/// <summary>Serves the Speculation Rules file that HTML pages point at through the <c>Speculation-Rules</c> header.</summary>
public sealed class WebPerformanceContributor : IWebContributor
{
    private readonly WebLogicConfigHolder _config;

    /// <summary>Creates the contributor.</summary>
    public WebPerformanceContributor(WebLogicConfigHolder config) => _config = config ?? throw new ArgumentNullException(nameof(config));

    /// <summary>Descriptor for this contributor.</summary>
    public static WebContributorDescriptor Descriptor { get; } = new()
    {
        Id = "weblogic.performance",
        Name = "Performance",
        Kind = "System",
        Description = "Speculation Rules for same-site navigation."
    };

    /// <inheritdoc/>
    public Task ContributeAsync(WebContributionBuilder builder, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(builder);
        builder.Map(WebRouteKind.Asset, WebPerformanceHeaders.SpeculationRulesPath, (request, _) =>
            {
                var config = _config.Current.Performance;
                if (config.SpeculationRules == "off")
                    return ValueTask.FromResult<WebResult>(WebResult.Status(404));
                var json = Encoding.UTF8.GetBytes(WebPerformanceHeaders.BuildRules(config, request.HttpContext.Request.PathBase.Value ?? ""));
                var result = new FileResult(new MemoryStream(json, writable: false), "application/speculationrules+json", downloadName: null, lastModified: null);
                result.WithHeader("Cache-Control", "public, max-age=300");
                return ValueTask.FromResult<WebResult>(result);
            }, "GET")
            .AllowAnonymous()
            .ExcludeFromOpenApi()
            .WithName("weblogic.speculation-rules")
            .WithDescription("Speculation Rules");
        return Task.CompletedTask;
    }
}
