using System.Buffers.Text;
using System.Net;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;

namespace CL.WebLogic.Testing.Services;

/// <summary>
/// An in-memory OpenID Connect issuer for tests: answers discovery and JWKS requests as an
/// <see cref="HttpMessageHandler"/> and signs access tokens (ES256 by default). Plug it into the
/// named client <c>WebOidcMetadata.HttpClientName</c>:
/// <code>services.AddHttpClient(WebOidcMetadata.HttpClientName).ConfigurePrimaryHttpMessageHandler(() => issuer);</code>
/// </summary>
public sealed class WebTestTokenIssuer : HttpMessageHandler
{
    private readonly ECDsa _key = ECDsa.Create(ECCurve.NamedCurves.nistP256);
    private int _jwksRequests;

    /// <summary>Creates an issuer at <paramref name="issuer"/> (an <c>https</c> URL).</summary>
    public WebTestTokenIssuer(string issuer = "https://idp.test") => Issuer = issuer.TrimEnd('/');

    /// <summary>The issuer URL (<c>iss</c> and authority).</summary>
    public string Issuer { get; }

    /// <summary>The key id of the signing key; change it to simulate a rotation.</summary>
    public string KeyId { get; set; } = "test-key-1";

    /// <summary>How many times the key set was fetched.</summary>
    public int JwksRequests => _jwksRequests;

    /// <summary>
    /// A signed token. <paramref name="claims"/> are merged over <c>iss</c>, <c>sub</c>, <c>aud</c>,
    /// <c>iat</c> and <c>exp</c> (10 minutes from <paramref name="now"/>); <paramref name="type"/> is the JOSE <c>typ</c>.
    /// </summary>
    public string CreateToken(string subject, string audience, object? claims = null, string type = "at+jwt", DateTimeOffset? now = null)
    {
        var issuedAt = now ?? DateTimeOffset.UtcNow;
        var payload = new JsonObject
        {
            ["iss"] = Issuer, ["sub"] = subject, ["aud"] = audience,
            ["iat"] = issuedAt.ToUnixTimeSeconds(), ["exp"] = issuedAt.AddMinutes(10).ToUnixTimeSeconds()
        };
        if (claims is not null)
            foreach (var (name, value) in JsonSerializer.SerializeToNode(claims)!.AsObject())
                payload[name] = value?.DeepClone();
        var header = new JsonObject { ["alg"] = "ES256", ["typ"] = type, ["kid"] = KeyId };
        var input = Base64Url.EncodeToString(Encoding.UTF8.GetBytes(header.ToJsonString())) + "."
            + Base64Url.EncodeToString(Encoding.UTF8.GetBytes(payload.ToJsonString()));
        var signature = _key.SignData(Encoding.ASCII.GetBytes(input), HashAlgorithmName.SHA256, DSASignatureFormat.IeeeP1363FixedFieldConcatenation);
        return input + "." + Base64Url.EncodeToString(signature);
    }

    /// <inheritdoc/>
    protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(request);
        var url = request.RequestUri!.GetLeftPart(UriPartial.Path);
        if (url == Issuer + "/.well-known/openid-configuration")
            return Json(new JsonObject
            {
                ["issuer"] = Issuer,
                ["authorization_endpoint"] = Issuer + "/authorize",
                ["token_endpoint"] = Issuer + "/token",
                ["jwks_uri"] = Issuer + "/jwks"
            });
        if (url == Issuer + "/jwks")
        {
            Interlocked.Increment(ref _jwksRequests);
            var point = _key.ExportParameters(false).Q;
            return Json(new JsonObject
            {
                ["keys"] = new JsonArray(new JsonObject
                {
                    ["kty"] = "EC", ["kid"] = KeyId, ["use"] = "sig", ["alg"] = "ES256", ["crv"] = "P-256",
                    ["x"] = Base64Url.EncodeToString(point.X!), ["y"] = Base64Url.EncodeToString(point.Y!)
                })
            });
        }
        return Task.FromResult(new HttpResponseMessage(HttpStatusCode.NotFound));
    }

    /// <inheritdoc/>
    protected override void Dispose(bool disposing)
    {
        if (disposing)
            _key.Dispose();
        base.Dispose(disposing);
    }

    private static Task<HttpResponseMessage> Json(JsonObject body) =>
        Task.FromResult(new HttpResponseMessage(HttpStatusCode.OK) { Content = new StringContent(body.ToJsonString(), Encoding.UTF8, "application/json") });
}
