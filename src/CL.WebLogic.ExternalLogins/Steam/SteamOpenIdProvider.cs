using System.Globalization;
using System.Text.RegularExpressions;
using CL.WebLogic.Auth.External;
using CL.WebLogic.Auth.Tokens;
using CL.WebLogic.Runtime.Models;
using CodeLogic.Core.Results;

namespace CL.WebLogic.ExternalLogins.Steam;

/// <summary>
/// "Sign in through Steam" — OpenID 2.0 against steamcommunity.com. No API key is needed: the
/// assertion is verified by posting it back to Steam (<c>check_authentication</c>). The toolkit's
/// <see cref="WebExternalLoginFlow"/> handles state, expiry and the return URL; this class only
/// speaks the provider's protocol. Register with <c>web.AddSteamLogin()</c>; the provider key is
/// the 64-bit SteamID. Steam gives no e-mail address.
/// </summary>
public sealed partial class SteamOpenIdProvider : IWebExternalLoginProvider
{
    private const string Endpoint = "https://steamcommunity.com/openid/login";
    private const string OpenIdNs = "http://specs.openid.net/auth/2.0";
    private const string IdentifierSelect = "http://specs.openid.net/auth/2.0/identifier_select";
    private static readonly TimeSpan NonceMaxAge = TimeSpan.FromMinutes(5);

    // OpenID 2.0 §11.4: these must be covered by the signature, or Steam's is_valid says nothing about them.
    private static readonly string[] MustBeSigned = ["op_endpoint", "return_to", "response_nonce", "assoc_handle", "claimed_id", "identity"];

    private const long MaxResponseBytes = 64 * 1024;

    private readonly IHttpClientFactory _http;
    private readonly TimeProvider _time;
    private readonly IWebOneTimeUseStore? _once;

    /// <summary>Creates the provider; with <paramref name="once"/>, each Steam assertion signs in once only.</summary>
    public SteamOpenIdProvider(IHttpClientFactory http, TimeProvider? time = null, IWebOneTimeUseStore? once = null)
    {
        _http = http;
        _time = time ?? TimeProvider.System;
        _once = once;
    }

    /// <inheritdoc/>
    public string Name => "steam";

    /// <inheritdoc/>
    public string DisplayName => "Steam";

    /// <inheritdoc/>
    public IReadOnlyList<string> RedirectOrigins { get; } = ["https://steamcommunity.com"];

    /// <inheritdoc/>
    public ValueTask<string> GetChallengeUrlAsync(WebExternalChallenge challenge, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(challenge);
        var returnTo = ReturnTo(challenge);
        var realm = new Uri(challenge.CallbackUrl).GetLeftPart(UriPartial.Authority);
        var query = string.Join('&', new[]
        {
            ("openid.ns", OpenIdNs),
            ("openid.mode", "checkid_setup"),
            ("openid.return_to", returnTo),
            ("openid.realm", realm),
            ("openid.identity", IdentifierSelect),
            ("openid.claimed_id", IdentifierSelect)
        }.Select(p => p.Item1 + "=" + Uri.EscapeDataString(p.Item2)));
        return ValueTask.FromResult(Endpoint + "?" + query);
    }

    /// <inheritdoc/>
    public async ValueTask<Result<WebExternalLoginInfo>> HandleCallbackAsync(WebRequestContext request, WebExternalChallenge challenge, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(request);
        ArgumentNullException.ThrowIfNull(challenge);
        var query = request.HttpContext.Request.Query;
        string Get(string key) => query.TryGetValue(key, out var v) ? v.ToString() : string.Empty;
        if (query.Any(p => p.Key.StartsWith("openid.", StringComparison.Ordinal) && p.Value.Count > 1))
            return Fail("The Steam response repeats a field.");

        if (Get("openid.mode") != "id_res")
            return Fail("The Steam sign-in was cancelled.");
        if (Get("openid.op_endpoint") != Endpoint || Get("openid.return_to") != ReturnTo(challenge))
            return Fail("The Steam response was not meant for this site.");
        var claimed = Get("openid.claimed_id");
        var match = ClaimedId().Match(claimed);
        if (!match.Success || Get("openid.identity") != claimed)
            return Fail("Steam returned an unexpected identity.");
        var signed = Get("openid.signed").Split(',');
        if (Get("openid.ns") != OpenIdNs || MustBeSigned.Any(field => !signed.Contains(field, StringComparer.Ordinal)))
            return Fail("The Steam response was not signed as expected.");
        if (!IsFreshNonce(Get("openid.response_nonce")))
            return Fail("The Steam response has expired; sign in again.");

        // Ask Steam whether it really issued this assertion.
        var fields = query.Where(p => p.Key.StartsWith("openid.", StringComparison.Ordinal))
            .Select(p => new KeyValuePair<string, string>(p.Key, p.Key == "openid.mode" ? "check_authentication" : p.Value.ToString()))
            .ToList();
        try
        {
            using var content = new FormUrlEncodedContent(fields);
            using var message = new HttpRequestMessage(HttpMethod.Post, new Uri(Endpoint)) { Content = content };
            using var response = await _http.CreateClient(WebExternalLoginHttp.ClientName).SendAsync(message, HttpCompletionOption.ResponseHeadersRead, cancellationToken).ConfigureAwait(false);
            await response.Content.LoadIntoBufferAsync(MaxResponseBytes, cancellationToken).ConfigureAwait(false);
            var body = await response.Content.ReadAsStringAsync(cancellationToken).ConfigureAwait(false);
            if (!response.IsSuccessStatusCode || !body.Split('\n').Any(line => line.Trim() == "is_valid:true"))
                return Fail("Steam did not confirm the sign-in.");
        }
        catch (HttpRequestException)
        {
            return Fail("Steam could not be reached; try again.");
        }
        catch (TaskCanceledException) when (!cancellationToken.IsCancellationRequested)
        {
            return Fail("Steam did not answer in time; try again.");
        }

        // check_authentication is stateless: Steam confirms the same assertion again, so spend its nonce here.
        if (_once is not null && !await _once.TryUseAsync("steam-nonce:" + Get("openid.response_nonce"), _time.GetUtcNow() + NonceMaxAge + TimeSpan.FromMinutes(2), cancellationToken).ConfigureAwait(false))
            return Fail("This Steam sign-in was already used; sign in again.");

        return Result<WebExternalLoginInfo>.Success(new WebExternalLoginInfo { Provider = Name, ProviderKey = match.Groups[1].Value });
    }

    // The nonce starts with its UTC issue time ("2026-10-30T12:00:00Z…").
    private bool IsFreshNonce(string nonce)
    {
        if (nonce.Length < 20 || !DateTimeOffset.TryParseExact(nonce[..20], "yyyy-MM-dd'T'HH:mm:ss'Z'", CultureInfo.InvariantCulture,
                DateTimeStyles.AssumeUniversal, out var issued))
            return false;
        var age = _time.GetUtcNow() - issued;
        return age <= NonceMaxAge && age >= -TimeSpan.FromMinutes(1);
    }

    private static string ReturnTo(WebExternalChallenge challenge) =>
        challenge.CallbackUrl + (challenge.CallbackUrl.Contains('?', StringComparison.Ordinal) ? "&" : "?") + "state=" + Uri.EscapeDataString(challenge.State);

    private static Result<WebExternalLoginInfo> Fail(string message) =>
        Result<WebExternalLoginInfo>.Failure(Error.Unauthorized("weblogic.external.failed", message));

    [GeneratedRegex(@"^https://steamcommunity\.com/openid/id/(7656119[0-9]{10})$", RegexOptions.CultureInvariant, matchTimeoutMilliseconds: 1000)]
    private static partial Regex ClaimedId();
}
