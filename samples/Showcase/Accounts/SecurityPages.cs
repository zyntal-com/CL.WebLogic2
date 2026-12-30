using System.Text.Encodings.Web;
using CL.WebLogic.Auth.Passkeys;
using CL.WebLogic.Auth.TwoFactor;
using CL.WebLogic.Auth.Users;
using CL.WebLogic.Results;
using CL.WebLogic.Routing;
using CL.WebLogic.Routing.Services;
using CL.WebLogic.Runtime.Models;
using CL.WebLogic.Templates.Escaping;
using Showcase.Pages;

namespace Showcase.Accounts;

/// <summary>
/// The signed-in person's passkeys, authenticator and recovery codes. Changing how you sign in asks for a sign-in no
/// older than a quarter of an hour.
/// </summary>
public sealed class SecurityPages : IWebContributor
{
    private const string Template = "templates/account/security";
    private static readonly TimeSpan Recent = TimeSpan.FromMinutes(15);
    private readonly WebTwoFactorService _twoFactor;

    /// <summary>Creates the contributor.</summary>
    public SecurityPages(WebTwoFactorService twoFactor) => _twoFactor = twoFactor;

    /// <inheritdoc/>
    public Task ContributeAsync(WebContributionBuilder builder, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(builder);
        builder.MapPage("/account", (r, ct) => ShowAsync(r, new Shown(), ct)).RequireRecentSignIn(Recent);
        var account = builder.MapGroup("/account");
        account.MapPage("/two-factor/start", StartAsync, "POST").RequireRecentSignIn(Recent).WithRateLimit("forms");
        account.MapPage("/two-factor/confirm", ConfirmAsync, "POST").RequireRecentSignIn(Recent).WithRateLimit("login");
        account.MapPage("/two-factor/off", OffAsync, "POST").RequireRecentSignIn(Recent).WithRateLimit("forms");
        account.MapPage("/recovery-codes", CodesAsync, "POST").RequireRecentSignIn(Recent).WithRateLimit("forms");
        account.MapPage("/passkeys/{id}/remove", async (r, ct) =>
        {
            await r.Auth.DeletePasskeyAsync(r.GetRouteValue("id") ?? "", ct).ConfigureAwait(false);
            return WebResult.Redirect("/account");
        }, "POST").RequireRecentSignIn(Recent).WithRateLimit("forms");
        account.MapApi("/passkeys/register/begin", async (r, ct) =>
        {
            var challenge = await r.Auth.BeginPasskeyRegistrationAsync(ct).ConfigureAwait(false);
            return challenge.IsSuccess ? WebResult.Json(challenge.Value!) : WebResult.Problem(400, challenge.Error!.Message);
        }, "POST").RequireRecentSignIn(Recent).WithRateLimit("forms");
        account.MapApi("/passkeys/register/finish", async (r, ct) =>
        {
            var body = await r.ReadJsonAsync<WebPasskeyRequest>(ct).ConfigureAwait(false) ?? new WebPasskeyRequest();
            var added = await r.Auth.CompletePasskeyRegistrationAsync(body, ct).ConfigureAwait(false);
            return added.IsSuccess
                ? WebResult.Json(new { ok = true, message = "The passkey is added.", redirect = "/account" })
                : WebResult.Json(new { ok = false, message = added.Error!.Message, redirect = (string?)null });
        }, "POST").RequireRecentSignIn(Recent).WithRateLimit("forms");
        return Task.CompletedTask;
    }

    private sealed record Shown(WebTwoFactorEnrollment? Enrollment = null, IReadOnlyList<string>? Codes = null, string? Problem = null);

    private async ValueTask<WebResult> ShowAsync(WebRequestContext request, Shown shown, CancellationToken cancellationToken)
    {
        if (await request.Auth.GetCurrentUserAsync(cancellationToken).ConfigureAwait(false) is not { } user)
            return WebResult.Redirect("/account/login");
        var enrollment = shown.Enrollment;
        // The QR code is a data: image made on the server, so it goes out as trusted HTML.
        var qr = enrollment?.QrCodeDataUri is { } image
            ? new WebHtml($"<img alt=\"QR code for your authenticator app\" width=\"200\" height=\"200\" src=\"{HtmlEncoder.Default.Encode(image)}\">")
            : WebHtml.Empty;
        return WebResult.Page(Template, new
        {
            Area = "account",
            user.UserName,
            Methods = string.Join(", ", request.Identity.AuthenticationMethods),
            Admin = user.Groups.Contains("admins"),
            user.TwoFactorEnabled,
            CodesLeft = user.TwoFactorEnabled ? await _twoFactor.RemainingRecoveryCodesAsync(user, cancellationToken).ConfigureAwait(false) : 0,
            Passkeys = (await request.Auth.ListPasskeysAsync(cancellationToken).ConfigureAwait(false))
                .Select(p => new { p.CredentialId, p.Name, Added = p.CreatedAt }).ToList(),
            Setup = enrollment is null ? null : new { Qr = qr, enrollment.Secret, Token = enrollment.EnrollmentToken },
            shown.Codes,
            shown.Problem
        }, PageMeta.Title("Your account"), shown.Problem is null ? 200 : 400);
    }

    private async ValueTask<WebResult> StartAsync(WebRequestContext request, CancellationToken cancellationToken)
    {
        var user = await request.Auth.GetCurrentUserAsync(cancellationToken).ConfigureAwait(false);
        return user is null || user.TwoFactorEnabled
            ? WebResult.Redirect("/account")
            : await ShowAsync(request, new Shown(_twoFactor.BeginEnrollment(user)), cancellationToken).ConfigureAwait(false);
    }

    private async ValueTask<WebResult> ConfirmAsync(WebRequestContext request, CancellationToken cancellationToken)
    {
        if (await request.Auth.GetCurrentUserAsync(cancellationToken).ConfigureAwait(false) is not { } user)
            return WebResult.Redirect("/account");
        var form = await request.ReadFormAsync(cancellationToken).ConfigureAwait(false);
        var confirmed = await _twoFactor.ConfirmEnrollmentAsync(user, form["enrollment"].ToString(), form["code"].ToString(), cancellationToken).ConfigureAwait(false);
        if (confirmed.IsFailure)
            return await ShowAsync(request, new Shown(Problem: confirmed.Error!.Message + " Start again."), cancellationToken).ConfigureAwait(false);
        await request.Auth.RefreshAsync(cancellationToken).ConfigureAwait(false);
        // Shown this once: not kept in the session and not put in an address.
        return await ShowAsync(request, new Shown(Codes: confirmed.Value), cancellationToken).ConfigureAwait(false);
    }

    private async ValueTask<WebResult> OffAsync(WebRequestContext request, CancellationToken cancellationToken)
    {
        if (await request.Auth.GetCurrentUserAsync(cancellationToken).ConfigureAwait(false) is { } user)
            await _twoFactor.DisableAsync(user, cancellationToken).ConfigureAwait(false);
        await request.Auth.RefreshAsync(cancellationToken).ConfigureAwait(false);
        return WebResult.Redirect("/account");
    }

    private async ValueTask<WebResult> CodesAsync(WebRequestContext request, CancellationToken cancellationToken)
    {
        if (await request.Auth.GetCurrentUserAsync(cancellationToken).ConfigureAwait(false) is not { TwoFactorEnabled: true } user)
            return WebResult.Redirect("/account");
        var codes = await _twoFactor.RegenerateRecoveryCodesAsync(user, cancellationToken).ConfigureAwait(false);
        return await ShowAsync(request, new Shown(Codes: codes), cancellationToken).ConfigureAwait(false);
    }
}
