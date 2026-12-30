using System.Buffers.Text;
using System.Security.Cryptography;
using CL.WebLogic.Auth.External;
using CL.WebLogic.Auth.Users;
using CL.WebLogic.Identity.Services;
using CL.WebLogic.Maintenance.Services;
using CL.WebLogic.Results;
using CL.WebLogic.Routing;
using CL.WebLogic.Routing.Services;
using CL.WebLogic.Runtime.Models;
using Showcase.Pages;

namespace Showcase.Accounts;

/// <summary>
/// What is connected to the signed-in person's account: apps let in through the identity provider and external logins,
/// each with a way to take it back. Admins also find the maintenance switch here.
/// </summary>
public sealed class ConnectedPages : IWebContributor
{
    /// <summary>The made-up app of a Development run.</summary>
    public const string PlannerId = "delivery-planner";

    /// <summary>Set in the session while the signed-in person is adding a provider: its name.</summary>
    public const string LinkingKey = "showcase.linking";

    private static readonly TimeSpan RecentSignIn = TimeSpan.FromMinutes(15);

    private readonly WebExternalLogins _logins;
    private readonly WebMaintenanceMode _maintenance;
    private readonly WebExternalLoginFlow _external;
    private readonly WebOidcConnectedApps? _apps;
    private readonly string _publicUrl;

    /// <summary>Creates the contributor; <paramref name="apps"/> is there when the site is an identity provider.</summary>
    public ConnectedPages(WebExternalLogins logins, WebMaintenanceMode maintenance, WebExternalLoginFlow external,
        CL.WebLogic.Configuration.Services.WebLogicConfigHolder config, WebOidcConnectedApps? apps = null)
    {
        _logins = logins;
        _maintenance = maintenance;
        _external = external;
        _apps = apps;
        _publicUrl = config.Current.PublicBaseUrl.TrimEnd('/');
    }

    /// <inheritdoc/>
    public Task ContributeAsync(WebContributionBuilder builder, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(builder);
        var account = builder.MapGroup("/account");
        account.MapPage("/apps", (r, ct) => ShowAsync(r, null, ct));
        account.MapPage("/apps/revoke", RevokeAsync, "POST").WithRateLimit("forms");
        account.MapPage("/apps/link", LinkAsync, "POST").WithRateLimit("forms");
        account.MapPage("/apps/unlink", UnlinkAsync, "POST").RequireRecentSignIn(RecentSignIn).WithRateLimit("forms");
        account.MapPage("/maintenance", SwitchAsync, "POST").RequireGroups("admins").WithRateLimit("forms");
        return Task.CompletedTask;
    }

    private async ValueTask<WebResult> ShowAsync(WebRequestContext request, string? problem, CancellationToken cancellationToken)
    {
        if (await request.Auth.GetCurrentUserAsync(cancellationToken).ConfigureAwait(false) is not { } user)
            return WebResult.Redirect("/account/login");
        var apps = _apps is null ? [] : await _apps.ListAsync(user.Id, cancellationToken).ConfigureAwait(false);
        var logins = await _logins.ListAsync(user, cancellationToken).ConfigureAwait(false);
        return WebResult.Page("templates/account/apps", new
        {
            Area = "apps",
            Apps = apps.Select(a => new { a.ClientId, a.Name, Permissions = string.Join(", ", a.Permissions), a.LastAuthorizedAt }).ToList(),
            Logins = logins.Select(l => new { l.Provider, l.DisplayName, l.CanRemove }).ToList(),
            Linkable = _external.Providers.Where(p => logins.All(l => l.Provider != p.Name)).Select(p => new { p.Name, p.DisplayName }).ToList(),
            ConnectUrl = _apps is null ? null : ConnectUrl(),
            Problem = problem
        }, PageMeta.Title("Connected apps"), problem is null ? 200 : 409);
    }

    // What the other app would send the browser to. Its code is never exchanged here, so the verifier is thrown away.
    private string ConnectUrl() => "/connect/authorize?response_type=code&client_id=" + PlannerId
        + "&redirect_uri=" + Uri.EscapeDataString(_publicUrl + "/account/apps")
        + "&scope=" + Uri.EscapeDataString("openid profile email")
        + "&code_challenge_method=S256&code_challenge=" + Base64Url.EncodeToString(SHA256.HashData(RandomNumberGenerator.GetBytes(32)));

    private async ValueTask<WebResult> RevokeAsync(WebRequestContext request, CancellationToken cancellationToken)
    {
        var clientId = (await request.ReadFormAsync(cancellationToken).ConfigureAwait(false))["app"].ToString();
        // The id of the signed-in person, never one from the form.
        if (_apps is not null && request.Identity.UserId is { } userId && clientId.Length > 0)
            await _apps.RevokeAsync(userId, clientId, cancellationToken).ConfigureAwait(false);
        return WebResult.Redirect("/account/apps");
    }

    /// <summary>Whether the person proved who they are recently enough to change how they sign in.</summary>
    public static bool SignedInRecently(WebRequestContext request) =>
        request.Identity.AuthenticatedAt is { } at && DateTimeOffset.UtcNow - at <= RecentSignIn;

    /// <summary>Where to send someone whose sign-in is too old; they come back to the connected apps page.</summary>
    public static WebResult SignInAgain() => WebResult.Redirect("/account/login?reauth=1&returnUrl=%2Faccount%2Fapps");

    // A new way to sign in is a change of credentials: a POST with CSRF, after a recent sign-in. The check is made
    // here because a plain form post refused by RequireRecentSignIn gets a bare 401 instead of the sign-in page.
    private async ValueTask<WebResult> LinkAsync(WebRequestContext request, CancellationToken cancellationToken)
    {
        var provider = (await request.ReadFormAsync(cancellationToken).ConfigureAwait(false))["provider"].ToString();
        if (!SignedInRecently(request))
            return SignInAgain();
        request.Session.SetString(LinkingKey, provider);
        return await _external.ChallengeAsync(request, provider, $"/account/external/{Uri.EscapeDataString(provider)}/callback",
            "/account/apps", cancellationToken).ConfigureAwait(false);
    }

    private async ValueTask<WebResult> UnlinkAsync(WebRequestContext request, CancellationToken cancellationToken)
    {
        var provider = (await request.ReadFormAsync(cancellationToken).ConfigureAwait(false))["provider"].ToString();
        if (await request.Auth.GetCurrentUserAsync(cancellationToken).ConfigureAwait(false) is not { } user)
            return WebResult.Redirect("/account/login");
        var removed = await _logins.RemoveAsync(user, provider, allowLast: false, cancellationToken).ConfigureAwait(false);
        // Removing it changed the security stamp: this session goes on, the others end.
        if (removed.IsSuccess)
            await request.Auth.RefreshAsync(cancellationToken).ConfigureAwait(false);
        // A form result: the form is sent by the client (so an old sign-in asks again) and posts plainly without it.
        return removed.IsSuccess
            ? FormResult.Success(redirect: "/account/apps")
            : await ShowAsync(request, removed.Error!.Message, cancellationToken).ConfigureAwait(false);
    }

    private async ValueTask<WebResult> SwitchAsync(WebRequestContext request, CancellationToken cancellationToken)
    {
        var on = (await request.ReadFormAsync(cancellationToken).ConfigureAwait(false))["on"] == "true";
        if (on)
            await _maintenance.TurnOnAsync(TimeSpan.FromMinutes(5), cancellationToken).ConfigureAwait(false);
        else
            await _maintenance.TurnOffAsync(cancellationToken).ConfigureAwait(false);
        return WebResult.Redirect("/account");
    }
}
