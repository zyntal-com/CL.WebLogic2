# Identity provider (add-on)

`CodeLogic.WebLogic.Identity` turns a WebLogic site into an OpenID Connect provider: other apps (a shop, a forum,
a mobile app, your own API clients) sign their users in with the site's accounts. Users sign in once, on the site,
with everything the site already has: passwords, passkeys, two-factor, external logins, lockout and suspension.

```csharp
builder.Services.AddCodeLogicWebLogic(web =>
{
    web.AddIdentityProvider(idp =>
    {
        idp.AddScope("orders:read", "Read your orders");
        idp.AddClient(new WebOidcClient
        {
            ClientId = "shop",
            DisplayName = "The shop",
            RedirectUris = { "https://shop.example.com/signin-oidc" },
            PostLogoutRedirectUris = { "https://shop.example.com/" },
            AllowedScopes = { "openid", "profile", "email", "offline_access", "orders:read" },
            GrantTypes = { "authorization_code", "refresh_token" },
            BackChannelLogoutUri = "https://shop.example.com/signout-backchannel"
        }.AddSecret(builder.Configuration["Shop:ClientSecret"]!));
    });
    web.UseSigningKeyFile("data/oidc-keys.json");
});
```

The issuer is the site's `PublicBaseUrl` (which must be set, https). Apps find everything else in
`/.well-known/openid-configuration`.

## What it supports

| Endpoint | Path | Notes |
| --- | --- | --- |
| Discovery | `/.well-known/openid-configuration` | |
| Keys | `/.well-known/jwks.json` | ES256 only |
| Authorize | `/connect/authorize` | `response_type=code`, PKCE S256 always, `prompt` none/login/consent/select_account, `max_age`, the `iss` response parameter (RFC 9207) |
| Pushed requests | `/connect/par` | RFC 9126; `RequirePushedAuthorization` per client |
| Token | `/connect/token` | `authorization_code`, `refresh_token`, `client_credentials` |
| Userinfo | `/connect/userinfo` | needs one of the provider's own access tokens with the `openid` scope |
| Revocation | `/connect/revoke` | RFC 7009 |
| Introspection | `/connect/introspect` | RFC 7662, confidential clients: their own tokens, or any with `MayIntrospectAnyToken` |
| End session | `/connect/endsession` | RP-initiated logout |

Not supported in this release: the implicit and hybrid flows, `response_mode=form_post`, request objects
(`request=`; use PAR), `private_key_jwt`, DPoP, dynamic client registration and custom-scheme redirect URIs
(native apps use `http://127.0.0.1:port/`).

Client authentication is `client_secret_basic`, `client_secret_post`, or none for public clients (which must use
PKCE, as every client must). Secrets are at least 32 characters and only their SHA-256 hash is kept; list several
hashes in `SecretHashes` while replacing one.

## Sign-in and consent

`/connect/authorize` checks the request first. An unknown client or an unregistered `redirect_uri` gets an error
page, never a redirect. Every other error goes back to the app.

A user who is not signed in is sent to `security.loginPath` with a `returnUrl` that resumes the request. With
`prompt=login`, or an old sign-in under `max_age`, they are sent there with `reauth=1`. The request waits for up to
`PendingAuthorizationLifetime` (15 minutes). A sign-in after the request sent the user there satisfies `prompt=login`
and `max_age` (so `max_age=0` works); `max_age` above 2147483647 seconds is refused with `invalid_request`.

The consent page lists the scope descriptions and asks once per client; a later request for more scopes asks
again. Set `RequireConsent = false` only for the site's own apps. Set `ConsentTemplate` (and `LogoutTemplate`) to
render your theme's page instead of the built-in one. The model has `client`, `user`, `scopes` (name, description),
`action` and `request`; post `request`, `decision=allow|deny` and the CSRF field to `action`.

A user sees and withdraws what they approved on a [connected apps](connected-apps.md) page.

## Tokens

- **Access tokens** are `at+jwt` (RFC 9068) by default and last 5 minutes. They carry `iss`, `sub`, `aud` (the issuer, or
  `AccessTokenAudience`), `client_id`, `scope`, `jti`, `grant_id` and `auth_time`. A client can use opaque tokens
  instead (`AccessTokenFormat = Opaque`), and any token with a `Sensitive` scope is opaque. Opaque tokens can be
  revoked at once and only the provider can read them (introspection).
- **ID tokens** carry `nonce`, `auth_time`, `amr`, `sid`, `at_hash` and the claims of the granted scopes.
- **Refresh tokens** are issued for `offline_access` to clients with the `refresh_token` grant. Every use replaces the
  token. If the same token comes back from the same client within `RefreshRetryWindow` (3 s), the same answer is
  returned, so a client whose response was lost is not punished. Any other reuse means the token was copied, and the
  whole grant is revoked. A grant lasts at most `RefreshTokenLifetime` (30 days), and an unused refresh token expires
  after `RefreshTokenIdleLifetime` (14 days).
- **Authorization codes** last 60 seconds and work once. A code used twice revokes everything issued with it.

The site's own APIs accept the provider's access tokens with no extra setup. The identity has `Scheme = "bearer"`,
the token's scopes, the user's groups and permissions, and the claims `client_id`, `grant_id`, `jti`, `scope` and
`sid`. A client-credentials token has the user id `client:{clientId}`. Tokens from other issuers are left to
`web.AddJwtBearer` and API keys.

Every token is checked against its grant on every request. It stops working when the grant is revoked, the user is
disabled or suspended, or the user's security stamp changed (password, e-mail, passkey or two-factor change).

A grant remembers the tenant and the issuer of the request it was issued on (`WebOidcGrant.TenantId` and `Issuer`).
Its codes, refresh tokens and access tokens work only there: on another tenant's host the token endpoint answers
`invalid_grant`, the APIs and userinfo answer 401, introspection says `active: false` and revocation does nothing.
This holds for site-wide clients too, with or without an issuer resolver. Grants saved by an earlier version have
neither and fall back to their client's tenant. A store of your own must save both properties.

Introspection answers a confidential client about its own tokens only. A resource server that checks tokens issued
to other clients needs `MayIntrospectAnyToken = true` on its client; anyone else gets `{"active": false}`.
Userinfo checks the access token itself again, so a bearer token from another issuer (`web.AddJwtBearer`) is refused
even if it carries `grant_id` and `client_id` claims.

## Claims

`profile` gives `name` and `preferred_username`; `email` gives `email` and `email_verified`. To release more, declare
a scope and add an `IWebOidcClaimsProvider` with `web.AddOidcClaimsProvider<T>()`. Providers run in registration
order and get the user, the granted scopes and the claims object.

## Signing out

- **RP-initiated logout.** With an `id_token_hint` for the signed-in user, `/connect/endsession` signs out at once.
  Without a hint, it asks first. A `post_logout_redirect_uri` must be registered for the client, and `state` is
  passed back.
- **Back-channel logout.** When a user signs out, every app they signed in to from that session with a
  `BackChannelLogoutUri` gets a `logout+jwt` (with `sid`, and as `iss` the issuer the user signed in with) through the
  shared outbound sender. The session's grants
  without `offline_access` end. A changed security stamp or a deleted account revokes all of the user's grants and
  notifies the apps.
- **Realtime.** Connections opened with a provider token close when its grant is revoked (`WebGrantRevokedEvent`).

## Keys

`WebSigningKeyRing` keeps ES256 keys. A new key is published `KeyPublishAhead` (2 days) before it starts signing,
every `KeyRotationInterval` (90 days). A retired key stays in the JWKS until every token it signed has expired.

Private keys are encrypted with ASP.NET data protection, so persist the data protection keys too. The default
`InMemorySigningKeyStore` makes new keys on every restart, which ends all sessions in client apps. For one server,
use `web.UseSigningKeyFile(path)`. A cluster needs a shared `IWebSigningKeyStore` and shared data protection keys.

## One provider per tenant

A site where each tenant has its own host can give each tenant its own apps and issuer:

```csharp
web.UseTenantResolver<HostTenantResolver>();
web.AddIdentityProvider(idp => { });                 // scopes; no fixed clients needed
web.UseOidcClientStore<TenantAppStore>();            // apps the tenants create
web.UseOidcIssuerResolver<TenantIssuers>();          // "https://" + the tenant's host
```

`IWebOidcClientStore.FindAsync(clientId)` returns the client (or null). Set `WebOidcClient.TenantId`: such a client is
unknown on every other tenant's host, and clients from the store must pass the same checks as registered ones (a
secret, https redirect URIs, declared scopes), or they are ignored. `IWebOidcIssuerResolver.IssuerFor(tenantId)` returns
the issuer of a tenant, or null for `PublicBaseUrl`; discovery, `iss`, `aud`, logout tokens and token checks then follow
the request's tenant, so a token from one tenant is rejected at another (and so is a site-wide client's token: it
belongs to the tenant it was issued on). Users sign in on the tenant's host, so they are
that tenant's users. With a resolver, `PublicBaseUrl` is not needed at startup (a request whose tenant has no issuer still needs it). All tenants share the signing keys. Client ids must be unique across the site.

## Storage and clusters

Grants, codes, pending requests, refresh tokens, opaque tokens and consents live in an `IWebOidcGrantStore`. The
default `InMemoryOidcGrantStore` is node-local: restarts forget every grant, and the cluster readiness check reports
it. A shared store must make `RedeemCodeAsync`, `TakePendingAsync` and `TryUseRefreshTokenAsync` atomic; the
single-use rules depend on it. Keep every property of `WebOidcGrant`, including `TenantId` and `Issuer`: a grant
saved without them is treated as one from an earlier version.

## CORS

Browser apps (public clients) call the token, userinfo and revocation endpoints from their own origin. Register a
policy with `web.AddCorsPolicy("oidc", p => p.WithOrigins("https://spa.example.com").AllowAnyHeader().WithMethods("GET", "POST"))`
and set `idp.CorsPolicy = "oidc"`. The authorize and consent pages never get CORS.

## Before going live

- Set `PublicBaseUrl`, persist the signing keys and the data protection keys, and use a shared grant store when you
  run more than one node.
- Keep access tokens short. Use opaque tokens (or `Sensitive` scopes) for anything you must be able to cut off at once.
- Read [Conformance](#conformance) below.

## Conformance

**The OpenID Foundation conformance suite has not been run against this provider, and it is not certified.** What has
been tested is in `tests/CL.WebLogic.Identity.Tests`: automated tests against a test site in the same process (code
flow with PKCE, consent, replayed codes, unregistered redirects, `max_age`, pushed requests, refresh rotation,
client credentials, introspection, revocation, userinfo, logout, tenants and signing keys). No third-party client
library is part of those tests.

### Known gaps

Found by reading the specifications and the suite's source (30 December 2026), not by running it. Expect certification
to fail until both are dealt with:

- **No RS256.** ID tokens are signed with ES256 only.
  [OpenID Connect Discovery](https://openid.net/specs/openid-connect-discovery-1_0.html) says RS256 must be listed in
  `id_token_signing_alg_values_supported`, and the suite checks for it.
- **PKCE is always required.** The suite's ordinary authorization request sends no `code_challenge`, so its Basic OP
  tests would stop at `/connect/authorize`.

Both need a change in the library (for example RS256 keys, and an opt-in per client to leave out PKCE for confidential
clients); no setting does it today.

### Profiles that apply

| Profile | Applies |
|---|---|
| Basic OP | Yes (`response_type=code`) |
| Config OP | Yes (discovery) |
| RP-Initiated Logout OP, with Back-Channel Logout OP | Yes. [Logout certification](https://openid.net/certification/connect_op_logout_testing/) needs RP-initiated logout and at least one of the other logout profiles |
| Implicit, Hybrid, Form Post, Dynamic, Session Management, Front-Channel Logout, 3rd-party initiated login | No: not supported |

### Running it before a stable release

1. Put a staging site with test accounts, and no real data, on a public `https` address. Set `PublicBaseUrl` to it and
   persist the keys.
2. Choose an alias nobody else will use. Register static clients (dynamic registration is not supported) with the
   redirect URI `https://www.certification.openid.net/test/a/<ALIAS>/callback`: two using `client_secret_basic` and one
   using `client_secret_post` (may be the first one).
3. For logout also register `.../test/a/<ALIAS>/post_logout_redirect` as a post-logout URI and
   `.../test/a/<ALIAS>/backchannel_logout` as `BackChannelLogoutUri`.
4. Sign in at [certification.openid.net](https://www.certification.openid.net/), create a plan for each profile and
   follow [the provider instructions](https://openid.net/certification/connect_op_testing/). Run every test; some ask
   for a screenshot.
5. A result of failed or interrupted blocks a profile. Look into warnings and skipped tests too.
6. To certify, publish the runs for certification and follow the
   [submission steps](https://openid.net/certification/how-to-submit-your-certification-request/). There is a
   [fee](https://openid.net/certification/fees/) per deployment; open-source implementations may get it waived.
   A certification covers the deployment and version tested.

To rehearse without a public address, the suite can also
[run locally in Docker](https://gitlab.com/openid/conformance-suite/-/wikis/Developers/Build-&-Run). The suite must be
able to reach your site over `https`.
