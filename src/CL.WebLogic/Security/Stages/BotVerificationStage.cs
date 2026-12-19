using System.Net;
using CL.WebLogic.Bots.Models;
using CL.WebLogic.Bots.Services;
using CL.WebLogic.Configuration.Services;
using CL.WebLogic.Security.Pipeline;

namespace CL.WebLogic.Security.Stages;

/// <summary>
/// Identifies requests whose User-Agent names a known crawler and verifies them (<see cref="WebBotVerifier"/>, or a
/// registered <see cref="IWebBotSignatureVerifier"/> for signed requests). The result is
/// <see cref="WebSecurityContext.Bot"/>; verified crawlers get their own rate-limit bucket. A crawler User-Agent from
/// a public address that is provably not the operator's is refused with 403 (<c>bots.refuseFakeCrawlers</c>).
/// Requests from private addresses are never refused: behind a misconfigured proxy every visitor looks like one.
/// </summary>
public sealed class BotVerificationStage : IWebSecurityStage
{
    private readonly WebBotVerifier _verifier;
    private readonly WebLogicConfigHolder _config;
    private readonly IWebBotSignatureVerifier[] _signatures;

    /// <summary>Creates the stage.</summary>
    public BotVerificationStage(WebBotVerifier verifier, WebLogicConfigHolder config, IEnumerable<IWebBotSignatureVerifier> signatures)
    {
        _verifier = verifier ?? throw new ArgumentNullException(nameof(verifier));
        _config = config ?? throw new ArgumentNullException(nameof(config));
        _signatures = signatures?.ToArray() ?? [];
    }

    /// <inheritdoc/>
    public string Name => "bot-verification";

    /// <inheritdoc/>
    public WebSecurityPhase Phase => WebSecurityPhase.PreRouting;

    /// <inheritdoc/>
    public int Order => 380;

    /// <inheritdoc/>
    public async ValueTask<WebSecurityDecision> ExecuteAsync(WebSecurityContext context, CancellationToken cancellationToken)
    {
        var config = _config.Current.Bots;
        var request = context.HttpContext.Request;

        if (_signatures.Length > 0 && request.Headers.ContainsKey("Signature") && request.Headers.ContainsKey("Signature-Input"))
        {
            foreach (var verifier in _signatures)
            {
                if (await verifier.VerifyAsync(context.HttpContext, cancellationToken).ConfigureAwait(false) is { Length: > 0 } name)
                {
                    var known = _verifier.Catalog.Bots.FirstOrDefault(b => string.Equals(b.Name, name, StringComparison.OrdinalIgnoreCase))
                        ?? new WebBotDefinition { Name = name, RobotsToken = name, Category = WebBotCategory.Other };
                    context.Bot = new WebBotIdentity(known, WebBotVerification.Verified);
                    return WebSecurityDecision.Continue;
                }
            }
        }

        if (_verifier.Catalog.Match(request.Headers.UserAgent.ToString()) is not { } bot)
            return WebSecurityDecision.Continue;
        if (!config.Verify || context.ClientIp is null || context.IpExempt)
        {
            context.Bot = new WebBotIdentity(bot, WebBotVerification.Unknown);
            return WebSecurityDecision.Continue;
        }

        var verification = await _verifier.VerifyAsync(bot, context.ClientIp, cancellationToken).ConfigureAwait(false);
        context.Bot = new WebBotIdentity(bot, verification);
        return verification == WebBotVerification.Fake && config.RefuseFakeCrawlers && IsPublic(context.ClientIp)
            ? WebSecurityDecision.Reject(403, "fake-crawler")
            : WebSecurityDecision.Continue;
    }

    /// <summary>True for public internet addresses (<see cref="Services.WebNetworkPolicy.IsPublic"/>).</summary>
    public static bool IsPublic(IPAddress address) => Services.WebNetworkPolicy.IsPublic(address);
}
