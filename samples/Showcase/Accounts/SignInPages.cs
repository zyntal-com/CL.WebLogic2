using CL.WebLogic.Auth.Accounts;
using CL.WebLogic.Auth.External;
using CL.WebLogic.Auth.Passkeys;
using CL.WebLogic.Auth.SignIn;
using CL.WebLogic.Auth.Users;
using CL.WebLogic.Results;
using CL.WebLogic.Routing;
using CL.WebLogic.Routing.Services;
using CL.WebLogic.Runtime.Models;
using Showcase.Pages;

namespace Showcase.Accounts;

/// <summary>
/// Signing in with a password, a passkey or an external provider, then a code or a recovery code. The toolkit does the
/// checking; these are the pages, in the kit's markup, and they work without JavaScript (passkeys excepted).
/// </summary>
public sealed class SignInPages : IWebContributor
{
    private const string LoginTemplate = "templates/account/sign-in";
    private const string CodeTemplate = "templates/account/two-factor";
    private readonly WebExternalLoginFlow _external;
    private readonly WebAccountService _accounts;
    private readonly bool _demo;

    /// <summary>Creates the contributor.</summary>
    public SignInPages(WebExternalLoginFlow external, WebAccountService accounts, IHostEnvironment environment)
    {
        _external = external;
        _accounts = accounts;
        _demo = environment.IsDevelopment();
    }

    /// <inheritdoc/>
    public Task ContributeAsync(WebContributionBuilder builder, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(builder);
        var account = builder.MapGroup("/account");
        account.MapPage("/login", ShowSignIn).AllowAnonymous();
        account.MapPage("/login", SignInAsync, "POST").AllowAnonymous().WithRateLimit("login");
        account.MapPage("/two-factor", (r, ct) => ShowCodeAsync(r, recovery: false, problem: null, ct)).AllowAnonymous();
        account.MapPage("/two-factor", (r, ct) => CodeAsync(r, recovery: false, ct), "POST").AllowAnonymous().WithRateLimit("login");
        account.MapPage("/recovery-code", (r, ct) => ShowCodeAsync(r, recovery: true, problem: null, ct)).AllowAnonymous();
        account.MapPage("/recovery-code", (r, ct) => CodeAsync(r, recovery: true, ct), "POST").AllowAnonymous().WithRateLimit("login");
        account.MapPage("/logout", async (r, ct) =>
        {
            await r.Auth.SignOutAsync(cancellationToken: ct).ConfigureAwait(false);
            return WebResult.Redirect("/");
        }, "POST").AllowAnonymous();
        account.MapPage("/external/{provider}", ChallengeAsync).AllowAnonymous().WithRateLimit("login");
        account.MapPage("/external/{provider}/callback", CallbackAsync).AllowAnonymous();

        account.MapApi("/passkeys/sign-in/begin", async (r, ct) => Challenge(await r.Auth.BeginPasskeySignInAsync(ct).ConfigureAwait(false)), "POST")
            .AllowAnonymous().WithRateLimit("login");
        account.MapApi("/passkeys/sign-in/finish", async (r, ct) =>
        {
            var body = await r.ReadJsonAsync<WebPasskeyRequest>(ct).ConfigureAwait(false) ?? new WebPasskeyRequest();
            return Outcome(r, await r.Auth.PasskeySignInAsync(body, ct).ConfigureAwait(false));
        }, "POST").AllowAnonymous().WithRateLimit("login");
        account.MapApi("/passkeys/two-factor/begin", async (r, ct) => Challenge(await r.Auth.BeginPasskeySecondFactorAsync(ct).ConfigureAwait(false)), "POST")
            .AllowAnonymous().WithRateLimit("login");
        account.MapApi("/passkeys/two-factor/finish", async (r, ct) =>
        {
            var body = await r.ReadJsonAsync<WebPasskeyRequest>(ct).ConfigureAwait(false) ?? new WebPasskeyRequest();
            return Outcome(r, await r.Auth.CompleteTwoFactorWithPasskeyAsync(body, ct).ConfigureAwait(false));
        }, "POST").AllowAnonymous().WithRateLimit("login");
        return Task.CompletedTask;
    }

    private static WebResult Challenge(CodeLogic.Core.Results.Result<WebPasskeyChallenge> challenge) =>
        challenge.IsSuccess ? WebResult.Json(challenge.Value!) : WebResult.Problem(400, challenge.Error!.Message);

    private static JsonResult Outcome(WebRequestContext request, WebSignInResult result) => WebResult.Json(result.Succeeded
        ? new { ok = true, message = (string?)null, redirect = (string?)ReturnUrl(request.GetQuery("returnUrl")) }
        : new { ok = false, message = (string?)"That passkey could not be used here.", redirect = (string?)null });

    // "/" is where nobody asked to go: the account page says more.
    private static string ReturnUrl(string? value) => WebRequestAuth.GetSafeReturnUrl(value) is var url && url != "/" ? url : "/account";

    private PageResult SignInPage(string returnUrl, bool again, string? problem, int status = 200) => WebResult.Page(LoginTemplate, new
    {
        Area = "account",
        ReturnUrl = returnUrl,
        ReturnQuery = Uri.EscapeDataString(returnUrl),
        Again = again,
        Problem = problem,
        Demo = _demo,
        DemoPassword = _demo ? DemoAccounts.Password : null,
        Providers = _external.Providers.Select(p => new { p.Name, p.DisplayName }).ToList()
    }, PageMeta.Title("Sign in"), status);

    private ValueTask<WebResult> ShowSignIn(WebRequestContext request, CancellationToken cancellationToken)
    {
        var again = request.GetQuery("reauth") == "1";
        var returnUrl = ReturnUrl(request.GetQuery("returnUrl"));
        return ValueTask.FromResult<WebResult>(request.IsAuthenticated && !again ? WebResult.Redirect(returnUrl) : SignInPage(returnUrl, again, null));
    }

    private async ValueTask<WebResult> SignInAsync(WebRequestContext request, CancellationToken cancellationToken)
    {
        var form = await request.ReadFormAsync(cancellationToken).ConfigureAwait(false);
        var returnUrl = ReturnUrl(form["returnUrl"]);
        var result = await request.Auth.PasswordSignInAsync(form["login"].ToString(), form["password"].ToString(), form["remember"] == "on", cancellationToken).ConfigureAwait(false);
        return result.Status switch
        {
            WebSignInStatus.Succeeded => WebResult.Redirect(returnUrl),
            WebSignInStatus.RequiresTwoFactor => WebResult.Redirect("/account/two-factor?returnUrl=" + Uri.EscapeDataString(returnUrl)),
            WebSignInStatus.Throttled or WebSignInStatus.LockedOut => SignInPage(returnUrl, false, "Too many attempts. Try again a little later.", 429),
            _ => SignInPage(returnUrl, false, "Wrong user name or password.", 400)
        };
    }

    private static async ValueTask<WebResult> ShowCodeAsync(WebRequestContext request, bool recovery, string? problem, CancellationToken cancellationToken)
    {
        if (!await request.Auth.IsSecondFactorPendingAsync(cancellationToken).ConfigureAwait(false))
            return WebResult.Redirect("/account/login");
        var returnUrl = ReturnUrl(request.GetQuery("returnUrl"));
        return WebResult.Page(CodeTemplate, new
        {
            Area = "account",
            Recovery = recovery,
            Problem = problem,
            ReturnQuery = Uri.EscapeDataString(returnUrl)
        }, PageMeta.Title("One more step"), problem is null ? 200 : 400);
    }

    private static async ValueTask<WebResult> CodeAsync(WebRequestContext request, bool recovery, CancellationToken cancellationToken)
    {
        var code = (await request.ReadFormAsync(cancellationToken).ConfigureAwait(false))["code"].ToString();
        var result = recovery
            ? await request.Auth.RedeemRecoveryCodeAsync(code, cancellationToken).ConfigureAwait(false)
            : await request.Auth.CompleteTwoFactorAsync(code, cancellationToken).ConfigureAwait(false);
        return result.Succeeded
            ? WebResult.Redirect(ReturnUrl(request.GetQuery("returnUrl")))
            : await ShowCodeAsync(request, recovery, "That code is not valid, or was used already.", cancellationToken).ConfigureAwait(false);
    }

    private async ValueTask<WebResult> ChallengeAsync(WebRequestContext request, CancellationToken cancellationToken)
    {
        var provider = request.GetRouteValue("provider") ?? "";
        return await _external.ChallengeAsync(request, provider, $"/account/external/{Uri.EscapeDataString(provider)}/callback",
            request.GetQuery("returnUrl"), cancellationToken).ConfigureAwait(false);
    }

    /// <summary>Signs in the linked account, links the one the signed-in person asked to add, or makes a new one.</summary>
    private async ValueTask<WebResult> CallbackAsync(WebRequestContext request, CancellationToken cancellationToken)
    {
        var outcome = await _external.HandleCallbackAsync(request, request.GetRouteValue("provider") ?? "", cancellationToken).ConfigureAwait(false);
        if (outcome.IsFailure)
            return SignInPage("/account", false, outcome.Error!.Message, 400);

        var (info, user) = (outcome.Value!.Info, outcome.Value.User);
        var returnUrl = ReturnUrl(outcome.Value.ReturnUrl);
        var current = await request.Auth.GetCurrentUserAsync(cancellationToken).ConfigureAwait(false);
        // Linking only happens when it was started from the connected apps page (see ConnectedPages).
        var provider = request.GetRouteValue("provider") ?? "";
        var linking = current is not null && string.Equals(request.Session.GetString(ConnectedPages.LinkingKey), provider, StringComparison.OrdinalIgnoreCase);
        request.Session.Remove(ConnectedPages.LinkingKey);
        if (user is null && current is not null)
        {
            if (!linking)
                return WebResult.Redirect("/account/apps");
            if (!ConnectedPages.SignedInRecently(request))
                return ConnectedPages.SignInAgain();
            var linked = await _external.LinkAsync(current, info, cancellationToken).ConfigureAwait(false);
            return linked.IsSuccess ? WebResult.Redirect(returnUrl) : SignInPage(returnUrl, true, linked.Error!.Message, 409);
        }
        if (user is null)
        {
            var created = await _accounts.RegisterAsync(new WebRegistration
            {
                UserName = info.Provider + "-" + info.ProviderKey, Groups = ["members"], SendVerificationEmail = false
            }, cancellationToken).ConfigureAwait(false);
            if (created.IsFailure || (await _external.LinkAsync(created.Value!, info, cancellationToken).ConfigureAwait(false)).IsFailure)
                return SignInPage(returnUrl, false, "An account could not be made for that sign-in.", 409);
            user = created.Value!;
        }

        // The account rules and the second factor apply, as after a password.
        var result = await request.Auth.SignInExternalAsync(user, info.Provider, cancellationToken: cancellationToken).ConfigureAwait(false);
        return result.Status switch
        {
            WebSignInStatus.Succeeded => WebResult.Redirect(returnUrl),
            WebSignInStatus.RequiresTwoFactor => WebResult.Redirect("/account/two-factor?returnUrl=" + Uri.EscapeDataString(returnUrl)),
            _ => SignInPage(returnUrl, false, "This account cannot sign in right now.", 403)
        };
    }
}
