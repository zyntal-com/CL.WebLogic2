using CL.WebLogic.Auth.Accounts;
using CL.WebLogic.Auth.External;
using CL.WebLogic.Runtime.Models;
using CodeLogic.Core.Results;
using Microsoft.AspNetCore.DataProtection;

namespace Showcase.Accounts;

/// <summary>
/// A stand-in for Google, Steam and the like, so external sign-in runs with no outside service: a page of this site
/// where you say who you are. Registered in Development only; it proves nothing about anyone.
/// </summary>
public sealed class PracticeProvider : IWebExternalLoginProvider
{
    /// <summary>The made-up identities it knows.</summary>
    public static IReadOnlyList<string> People { get; } = ["gull", "heron", "puffin"];

    private readonly IDataProtector _protector;

    /// <summary>Creates the provider.</summary>
    public PracticeProvider(IDataProtectionProvider protection) => _protector = protection.CreateProtector("Showcase.Practice.v1");

    /// <inheritdoc/>
    public string Name => "practice";

    /// <inheritdoc/>
    public string DisplayName => "Practice provider";

    /// <inheritdoc/>
    public ValueTask<string> GetChallengeUrlAsync(WebExternalChallenge challenge, CancellationToken cancellationToken) =>
        ValueTask.FromResult(new Uri(new Uri(challenge.CallbackUrl), "../../practice-provider?state=" + Uri.EscapeDataString(challenge.State)).AbsoluteUri);

    /// <summary>What the picker sends back: the chosen person, sealed to this sign-in attempt.</summary>
    public string Vouch(string state, string person) => _protector.CreateProtector(state).Protect(person);

    /// <inheritdoc/>
    public ValueTask<Result<WebExternalLoginInfo>> HandleCallbackAsync(WebRequestContext request, WebExternalChallenge challenge, CancellationToken cancellationToken)
    {
        string? person = null;
        try
        {
            person = _protector.CreateProtector(challenge.State).Unprotect(request.GetQuery("who") ?? "");
        }
        catch (System.Security.Cryptography.CryptographicException)
        {
            // Not sealed by the picker for this attempt.
        }
        return ValueTask.FromResult(person is not null && People.Contains(person)
            ? Result<WebExternalLoginInfo>.Success(new WebExternalLoginInfo { Provider = Name, ProviderKey = person, UserName = person })
            : Result<WebExternalLoginInfo>.Failure(Error.Validation(WebAuthErrorCodes.ExternalState, "The practice provider did not vouch for anyone.")));
    }
}
