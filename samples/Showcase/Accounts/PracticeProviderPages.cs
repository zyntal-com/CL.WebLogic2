using CL.WebLogic.Results;
using CL.WebLogic.Routing;
using CL.WebLogic.Routing.Services;
using Showcase.Pages;

namespace Showcase.Accounts;

/// <summary>The practice provider's own page (Development only).</summary>
public sealed class PracticeProviderPages : IWebContributor
{
    private readonly PracticeProvider _provider;

    /// <summary>Creates the contributor.</summary>
    public PracticeProviderPages(PracticeProvider provider) => _provider = provider;

    /// <inheritdoc/>
    public Task ContributeAsync(WebContributionBuilder builder, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(builder);
        builder.MapPage("/account/practice-provider", (r, _) => ValueTask.FromResult<WebResult>(WebResult.Page(
            "templates/account/practice-provider", new { Area = "account", State = r.GetQuery("state"), PracticeProvider.People }, PageMeta.Title("Practice provider"))))
            .AllowAnonymous();
        builder.MapPage("/account/practice-provider", async (r, ct) =>
        {
            var form = await r.ReadFormAsync(ct).ConfigureAwait(false);
            var state = form["state"].ToString();
            var person = form["who"].ToString();
            // A fixed address of this site: nothing from the request decides where the browser goes.
            return WebResult.Redirect("/account/external/practice/callback?state=" + Uri.EscapeDataString(state)
                + "&who=" + Uri.EscapeDataString(_provider.Vouch(state, person)));
        }, "POST").AllowAnonymous().WithRateLimit("login");
        return Task.CompletedTask;
    }
}
