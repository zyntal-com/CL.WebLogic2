using System.Text.Json;
using CL.WebLogic.Hosting.Services;
using CL.WebLogic.Security.Identity;
using CL.WebLogic.Security.Jose;
using CL.WebLogic.Security.Pipeline;

namespace CL.WebLogic.Auth.Handlers;

/// <summary>
/// <see cref="IWebBearerTokenValidator"/> for JWT access tokens from an OpenID Connect issuer
/// (registered by <c>web.AddJwtBearer(...)</c>). Keys come from the issuer's discovery document
/// and are refreshed when a token names an unknown key id.
/// </summary>
public sealed class JwtBearerTokenValidator : IWebBearerTokenValidator
{
    private readonly WebJwtBearerOptions _options;
    private readonly WebOidcMetadata _metadata;
    private readonly IWebLogicContext _context;
    private readonly TimeProvider _time;

    /// <summary>Creates the validator.</summary>
    public JwtBearerTokenValidator(WebJwtBearerOptions options, WebOidcMetadata metadata, IWebLogicContext context, TimeProvider? time = null)
    {
        _options = options ?? throw new ArgumentNullException(nameof(options));
        _metadata = metadata ?? throw new ArgumentNullException(nameof(metadata));
        _context = context ?? throw new ArgumentNullException(nameof(context));
        _time = time ?? TimeProvider.System;
    }

    /// <inheritdoc/>
    public async ValueTask<WebIdentity?> ValidateAsync(string token, WebSecurityContext context, CancellationToken cancellationToken)
    {
        if (!WebJwt.TryParse(token, out _))
            return null; // not a JWT: leave it as an invalid bearer token without a network call

        WebOidcConfiguration configuration;
        IReadOnlyList<WebJsonWebKey> keys;
        try
        {
            configuration = await _metadata.GetConfigurationAsync(_options.Authority, cancellationToken).ConfigureAwait(false);
            keys = await _metadata.GetKeysAsync(configuration.JwksUri, refresh: false, cancellationToken).ConfigureAwait(false);
        }
        catch (Exception ex) when (IsFetchFailure(ex, cancellationToken))
        {
            _context.Logger.Warning($"JWT bearer: the keys of '{_options.Authority}' could not be loaded: {ex.Message}");
            return null;
        }

        var parameters = new WebJwtValidationParameters
        {
            Issuer = configuration.Issuer,
            Audience = _options.Audience,
            Now = _time.GetUtcNow(),
            ClockSkew = _options.ClockSkew,
            AllowedTypes = _options.AllowedTypes,
            CheckAuthorizedParty = false
        };
        var (claims, error) = WebJwtValidator.Validate(token, keys, parameters);
        if (error == "unknown signing key")
        {
            try
            {
                keys = await _metadata.GetKeysAsync(configuration.JwksUri, refresh: true, cancellationToken).ConfigureAwait(false);
            }
            catch (Exception ex) when (IsFetchFailure(ex, cancellationToken))
            {
                // The issuer is unreachable: the token is refused (401), not a server error (500).
                _context.Logger.Warning($"JWT bearer: the keys of '{_options.Authority}' could not be refreshed: {ex.Message}");
                return null;
            }
            (claims, error) = WebJwtValidator.Validate(token, keys, parameters);
        }
        if (claims is not { } payload)
        {
            _context.Logger.Debug($"JWT bearer token refused: {error}");
            return null;
        }
        return Map(payload);
    }

    // A failed discovery or key fetch (network, HTTP status, bad document, HTTP client timeout), not the caller cancelling.
    private static bool IsFetchFailure(Exception ex, CancellationToken cancellationToken) =>
        ex is HttpRequestException or InvalidOperationException or JsonException
        || (ex is OperationCanceledException && !cancellationToken.IsCancellationRequested);

    private WebIdentity? Map(JsonElement claims)
    {
        if (Text(claims, "sub") is not { Length: > 0 } subject)
            return null;
        var identity = new WebIdentity
        {
            UserId = subject,
            UserName = Text(claims, _options.NameClaim) ?? subject,
            Scheme = WebAuthenticationSchemes.Bearer,
            IsAmbient = false,
            Scopes = [.. _options.ScopeClaims.SelectMany(c => List(claims, c, splitSpaces: true)).Distinct(StringComparer.Ordinal)],
            Groups = _options.GroupsClaim is { } groups ? List(claims, groups, splitSpaces: false) : [],
            Permissions = _options.PermissionsClaim is { } permissions ? List(claims, permissions, splitSpaces: false) : [],
            TenantId = _options.TenantClaim is { } tenant ? Text(claims, tenant) : null,
            AuthenticationMethods = List(claims, "amr", splitSpaces: false) is { Count: > 0 } amr ? amr : ["bearer"],
            AuthenticatedAt = Number(claims, "auth_time") is { } authTime ? DateTimeOffset.FromUnixTimeSeconds(authTime) : null,
            ExpiresAt = Number(claims, "exp") is { } exp ? DateTimeOffset.FromUnixTimeSeconds(exp) : null,
            Claims = claims.EnumerateObject().Where(p => p.Value.ValueKind == JsonValueKind.String)
                .ToDictionary(p => p.Name, p => p.Value.GetString()!, StringComparer.Ordinal)
        };
        return _options.MapIdentity is { } map ? map(claims, identity) : identity;
    }

    private static string? Text(JsonElement claims, string name) =>
        claims.TryGetProperty(name, out var value) && value.ValueKind == JsonValueKind.String ? value.GetString() : null;

    private static long? Number(JsonElement claims, string name) =>
        claims.TryGetProperty(name, out var value) && value.ValueKind == JsonValueKind.Number && value.TryGetInt64(out var number) ? number : null;

    private static List<string> List(JsonElement claims, string name, bool splitSpaces)
    {
        if (!claims.TryGetProperty(name, out var value))
            return [];
        return value.ValueKind switch
        {
            JsonValueKind.String when splitSpaces => [.. value.GetString()!.Split(' ', StringSplitOptions.RemoveEmptyEntries)],
            JsonValueKind.String => [value.GetString()!],
            JsonValueKind.Array => [.. value.EnumerateArray().Where(v => v.ValueKind == JsonValueKind.String).Select(v => v.GetString()!)],
            _ => []
        };
    }
}
