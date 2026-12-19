# CodeLogic.WebLogic.Identity

Turns a WebLogic site into an OpenID Connect provider: other apps sign their users in with the site's accounts.

```csharp
web.AddIdentityProvider(idp => idp.AddClient(new WebOidcClient
{
    ClientId = "shop",
    DisplayName = "The shop",
    RedirectUris = { "https://shop.example.com/signin-oidc" },
    PostLogoutRedirectUris = { "https://shop.example.com/" },
    AllowedScopes = { "openid", "profile", "email", "offline_access" },
    GrantTypes = { "authorization_code", "refresh_token" }
}.AddSecret(builder.Configuration["Shop:ClientSecret"]!)));
```

- Authorization code with PKCE (S256, always), pushed authorization requests, `iss` in the response.
- Refresh token rotation: a retry of the same refresh within a few seconds gets the same answer; any other reuse
  revokes the whole grant.
- Client credentials, discovery, JWKS (ES256, rotated, private keys encrypted with ASP.NET data protection),
  userinfo, revocation, introspection, RP-initiated logout and back-channel logout.
- Short-lived `at+jwt` access tokens, or opaque ones per client or for sensitive scopes.

See the WebLogic guide "Identity provider" for the whole story.
