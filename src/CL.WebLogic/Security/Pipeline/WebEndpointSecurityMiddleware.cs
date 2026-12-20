using CL.WebLogic.Diagnostics.Services;
using CL.WebLogic.Routing.Models;
using Microsoft.AspNetCore.Http;
using Microsoft.Extensions.DependencyInjection;

namespace CL.WebLogic.Security.Pipeline;

/// <summary>
/// Runs the <see cref="WebSecurityPhase.Endpoint"/> stages once routing has run. Placed before output caching, so a
/// cached response can never skip authorization. Requests no endpoint matched run them too (with no route): app
/// middleware after <c>UseCodeLogicWebLogic</c> (<c>app.Run</c>, <c>Map</c> branches) sees the signed-in user, so it
/// gets the body limits and, when WebLogic cookies were sent, the CSRF check. A stage must therefore expect
/// <see cref="WebSecurityContext.Route"/> and the endpoint to be null.
/// </summary>
public sealed class WebEndpointSecurityMiddleware
{
    private readonly RequestDelegate _next;
    private readonly WebSecurityPipeline _pipeline;
    private readonly WebSecurityResponder _responder;
    private readonly WebLogicMetrics? _metrics;

    /// <summary>Creates the middleware.</summary>
    public WebEndpointSecurityMiddleware(RequestDelegate next, WebSecurityPipeline pipeline, WebSecurityResponder responder)
        : this(next, pipeline, responder, null)
    {
    }

    /// <summary>Creates the middleware with tracing (a span per run when a listener samples it).</summary>
    [ActivatorUtilitiesConstructor]
    public WebEndpointSecurityMiddleware(RequestDelegate next, WebSecurityPipeline pipeline, WebSecurityResponder responder, WebLogicMetrics? metrics)
    {
        _next = next ?? throw new ArgumentNullException(nameof(next));
        _pipeline = pipeline ?? throw new ArgumentNullException(nameof(pipeline));
        _responder = responder ?? throw new ArgumentNullException(nameof(responder));
        _metrics = metrics;
    }

    /// <summary>Processes the request.</summary>
    public async Task InvokeAsync(HttpContext httpContext)
    {
        var security = WebSecurityContext.Get(httpContext);
        if (security is null)
        {
            await _next(httpContext).ConfigureAwait(false);
            return;
        }

        security.Route = httpContext.GetEndpoint()?.Metadata.GetMetadata<WebRouteMetadata>();
        var cancellationToken = httpContext.RequestAborted;
        using (var activity = _metrics?.StartSecurityPhase(WebSecurityPhase.Endpoint))
        {
            foreach (var stage in _pipeline.GetStages(WebSecurityPhase.Endpoint))
            {
                var decision = await stage.ExecuteAsync(security, cancellationToken).ConfigureAwait(false);
                if (!decision.IsContinue)
                {
                    WebLogicMetrics.MarkRejected(activity, stage.Name, decision.Reason, decision.StatusCode);
                    await _responder.WriteAsync(security, stage, decision, cancellationToken).ConfigureAwait(false);
                    return;
                }
            }
            activity?.SetTag(Diagnostics.Models.WebLogicInstruments.SecurityOutcomeTag, "passed");
        }

        await _next(httpContext).ConfigureAwait(false);
    }
}
