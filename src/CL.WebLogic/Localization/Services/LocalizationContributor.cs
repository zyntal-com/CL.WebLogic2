using CL.WebLogic.Configuration.Services;
using CL.WebLogic.Results;
using CL.WebLogic.Routing;
using CL.WebLogic.Routing.Models;
using CL.WebLogic.Routing.Services;
using CL.WebLogic.Runtime.Services;
using Microsoft.AspNetCore.Http;

namespace CL.WebLogic.Localization.Services;

/// <summary>
/// The culture switch endpoint, mapped only when localization is enabled at startup:
/// <c>GET {Localization.SwitchPath}?culture=sv&amp;returnUrl=/page</c> sets the culture cookie and
/// redirects to the (local) return URL. A form post with the fields <c>culture</c> and <c>returnUrl</c> (and the
/// CSRF token, like any post) does the same; with <c>Localization.SwitchRequiresPost</c> only the post does, and
/// a GET answers 405. An unsupported culture answers 400 and sets nothing.
/// </summary>
public sealed class LocalizationContributor : IWebContributor
{
    /// <summary>Descriptor of the built-in localization routes.</summary>
    public static WebContributorDescriptor Descriptor { get; } = new()
    {
        Id = "weblogic.localization",
        Name = "WebLogic localization",
        Kind = "System",
        Description = "Sets the culture cookie."
    };

    private readonly WebLogicConfigHolder _config;
    private readonly WebCultureCookie _cookie;

    /// <summary>Creates the contributor.</summary>
    public LocalizationContributor(WebLogicConfigHolder config, WebCultureCookie cookie)
    {
        _config = config ?? throw new ArgumentNullException(nameof(config));
        _cookie = cookie ?? throw new ArgumentNullException(nameof(cookie));
    }

    /// <inheritdoc/>
    public Task ContributeAsync(WebContributionBuilder builder, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(builder);
        var config = _config.Current.Localization;
        if (!config.Enabled)
            return Task.CompletedTask;

        builder.Map(WebRouteKind.System, config.SwitchPath, async (request, cancellationToken) =>
        {
            var settings = _config.Current.Localization;
            string? culture, returnUrl;
            if (HttpMethods.IsPost(request.HttpContext.Request.Method))
            {
                var form = await request.ReadFormAsync(cancellationToken).ConfigureAwait(false);
                (culture, returnUrl) = (form[settings.QueryParameter].ToString(), form["returnUrl"].ToString());
            }
            else if (settings.SwitchRequiresPost)
            {
                // Read per request: the setting applies without a restart.
                request.HttpContext.Response.Headers.Allow = "POST";
                return WebResult.Status(405);
            }
            else
                (culture, returnUrl) = (request.GetQuery(settings.QueryParameter), request.GetQuery("returnUrl"));

            if (!_cookie.TrySet(request.HttpContext, culture))
                return WebResult.Status(400);
            return WebResult.Redirect(WebUrl.SafeReturnUrl(returnUrl));
        }, "GET", "POST")
        .AllowAnonymous()
        .WithName("weblogic.culture")
        .WithDescription("Sets the culture cookie and redirects to a local return URL.");
        return Task.CompletedTask;
    }
}
