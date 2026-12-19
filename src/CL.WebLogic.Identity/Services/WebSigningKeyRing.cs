using System.Buffers.Text;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;
using CL.WebLogic.Identity.Models;
using CL.WebLogic.Identity.Stores;
using CL.WebLogic.Security.Jose;
using Microsoft.AspNetCore.DataProtection;

namespace CL.WebLogic.Identity.Services;

/// <summary>
/// The provider's ES256 keys. One key signs; the next one is published <c>KeyPublishAhead</c> before it takes over
/// (every <c>KeyRotationInterval</c>), and a retired key stays published until every token it signed has expired.
/// Private keys are stored encrypted with ASP.NET data protection.
/// </summary>
public sealed class WebSigningKeyRing : IDisposable
{
    private static readonly TimeSpan ReloadEvery = TimeSpan.FromMinutes(5);
    private static readonly TimeSpan ClockSkew = TimeSpan.FromMinutes(5);

    private readonly IWebSigningKeyStore _store;
    private readonly IDataProtector _protector;
    private readonly WebIdentityProviderOptions _options;
    private readonly TimeProvider _time;
    private readonly SemaphoreSlim _lock = new(1, 1);
    private State? _state;

    /// <summary>Creates the key ring.</summary>
    public WebSigningKeyRing(IWebSigningKeyStore store, IDataProtectionProvider protection, WebIdentityProviderOptions options, TimeProvider? time = null)
    {
        _store = store ?? throw new ArgumentNullException(nameof(store));
        ArgumentNullException.ThrowIfNull(protection);
        _protector = protection.CreateProtector("CL.WebLogic.Identity.SigningKeys");
        _options = options ?? throw new ArgumentNullException(nameof(options));
        _time = time ?? TimeProvider.System;
    }

    private sealed record State(IReadOnlyList<WebSigningKeyRecord> Records, string SigningKeyId, byte[] SigningKey, IReadOnlyList<WebJsonWebKey> PublicKeys, DateTimeOffset LoadedAt);

    /// <inheritdoc/>
    public void Dispose() => _lock.Dispose();

    /// <summary>Signs <paramref name="payload"/> as a JWS with header <c>typ</c> = <paramref name="type"/>.</summary>
    public async Task<string> SignAsync(string type, JsonObject payload, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(payload);
        var state = await GetStateAsync(cancellationToken).ConfigureAwait(false);
        var header = new JsonObject { ["alg"] = "ES256", ["typ"] = type, ["kid"] = state.SigningKeyId };
        var input = Base64Url.EncodeToString(Encoding.UTF8.GetBytes(header.ToJsonString())) + "."
            + Base64Url.EncodeToString(Encoding.UTF8.GetBytes(payload.ToJsonString()));
        using var key = ECDsa.Create();
        key.ImportPkcs8PrivateKey(state.SigningKey, out _);
        var signature = key.SignData(Encoding.ASCII.GetBytes(input), HashAlgorithmName.SHA256, DSASignatureFormat.IeeeP1363FixedFieldConcatenation);
        return input + "." + Base64Url.EncodeToString(signature);
    }

    /// <summary>The published public keys, for checking tokens.</summary>
    public async Task<IReadOnlyList<WebJsonWebKey>> GetPublicKeysAsync(CancellationToken cancellationToken) =>
        (await GetStateAsync(cancellationToken).ConfigureAwait(false)).PublicKeys;

    /// <summary>The JWKS document.</summary>
    public async Task<JsonObject> GetJwksAsync(CancellationToken cancellationToken)
    {
        var state = await GetStateAsync(cancellationToken).ConfigureAwait(false);
        return new JsonObject { ["keys"] = new JsonArray([.. state.Records.Select(r => JsonNode.Parse(r.PublicJwk))]) };
    }

    /// <summary>The stored keys (for diagnostics and tests).</summary>
    public async Task<IReadOnlyList<WebSigningKeyRecord>> GetKeysAsync(CancellationToken cancellationToken) =>
        (await GetStateAsync(cancellationToken).ConfigureAwait(false)).Records;

    private async Task<State> GetStateAsync(CancellationToken cancellationToken)
    {
        var now = _time.GetUtcNow();
        var state = Volatile.Read(ref _state);
        if (state is not null && now - state.LoadedAt < ReloadEvery && !NeedsChange(state.Records, now))
            return state;

        await _lock.WaitAsync(cancellationToken).ConfigureAwait(false);
        try
        {
            state = Volatile.Read(ref _state);
            if (state is not null && now - state.LoadedAt < ReloadEvery && !NeedsChange(state.Records, now))
                return state;
            var records = await _store.LoadAsync(cancellationToken).ConfigureAwait(false);
            var updated = Update(records, now);
            if (!ReferenceEquals(updated, records))
            {
                await _store.SaveAsync(updated, cancellationToken).ConfigureAwait(false);
                // Another node may have rotated at the same moment: use what the store holds now.
                records = await _store.LoadAsync(cancellationToken).ConfigureAwait(false);
                updated = Update(records, now);
                if (!ReferenceEquals(updated, records))
                    await _store.SaveAsync(updated, cancellationToken).ConfigureAwait(false);
            }
            state = Build(updated, now);
            Volatile.Write(ref _state, state);
            return state;
        }
        finally
        {
            _lock.Release();
        }
    }

    // True when the cached keys need a rotation step (a key to publish, activate or remove).
    private bool NeedsChange(IReadOnlyList<WebSigningKeyRecord> records, DateTimeOffset now) => !ReferenceEquals(Update(records, now), records);

    // The keys as they should be at now; the same list when nothing changes.
    private IReadOnlyList<WebSigningKeyRecord> Update(IReadOnlyList<WebSigningKeyRecord> records, DateTimeOffset now)
    {
        var changed = false;
        var keepFor = _options.LongestSignedTokenLifetime + ClockSkew;
        var keys = records.Where(r => r.RetiredAt is not { } retired || retired + keepFor > now).ToList();
        changed |= keys.Count != records.Count;

        var signing = keys.Where(k => k.ActivatesAt <= now).OrderByDescending(k => k.ActivatesAt).FirstOrDefault();
        if (signing is null)
        {
            signing = Create(now, now);
            keys.Add(signing);
            changed = true;
        }
        for (var i = 0; i < keys.Count; i++)
        {
            if (keys[i].KeyId != signing.KeyId && keys[i].ActivatesAt <= now && keys[i].RetiredAt is null)
            {
                keys[i] = keys[i] with { RetiredAt = signing.ActivatesAt };
                changed = true;
            }
        }
        var rotateAt = signing.ActivatesAt + _options.KeyRotationInterval;
        if (now >= rotateAt - _options.KeyPublishAhead && !keys.Any(k => k.ActivatesAt > signing.ActivatesAt))
        {
            var activatesAt = rotateAt > now + _options.KeyPublishAhead ? rotateAt : now + _options.KeyPublishAhead;
            keys.Add(Create(now, activatesAt));
            changed = true;
        }
        return changed ? keys : records;
    }

    private WebSigningKeyRecord Create(DateTimeOffset now, DateTimeOffset activatesAt)
    {
        using var key = ECDsa.Create(ECCurve.NamedCurves.nistP256);
        var kid = WebOidcCrypto.NewId();
        var point = key.ExportParameters(false).Q;
        var jwk = new JsonObject
        {
            ["kty"] = "EC", ["crv"] = "P-256", ["use"] = "sig", ["alg"] = "ES256", ["kid"] = kid,
            ["x"] = Base64Url.EncodeToString(point.X!), ["y"] = Base64Url.EncodeToString(point.Y!)
        };
        return new WebSigningKeyRecord
        {
            KeyId = kid,
            ProtectedPrivateKey = Base64Url.EncodeToString(_protector.Protect(key.ExportPkcs8PrivateKey())),
            PublicJwk = jwk.ToJsonString(),
            CreatedAt = now,
            ActivatesAt = activatesAt
        };
    }

    private State Build(IReadOnlyList<WebSigningKeyRecord> records, DateTimeOffset now)
    {
        var signing = records.Where(k => k.ActivatesAt <= now).OrderByDescending(k => k.ActivatesAt).First();
        byte[] privateKey;
        try
        {
            privateKey = _protector.Unprotect(Base64Url.DecodeFromChars(signing.ProtectedPrivateKey));
        }
        catch (CryptographicException ex)
        {
            throw new InvalidOperationException(
                $"The signing key '{signing.KeyId}' cannot be decrypted. Persist the ASP.NET data protection keys (and share them between nodes) with the signing key store.", ex);
        }
        var publicKeys = new List<WebJsonWebKey>();
        foreach (var record in records)
        {
            using var document = JsonDocument.Parse(record.PublicJwk);
            if (WebJsonWebKey.FromJson(document.RootElement) is { } key)
                publicKeys.Add(key);
        }
        return new State(records, signing.KeyId, privateKey, publicKeys, now);
    }
}
