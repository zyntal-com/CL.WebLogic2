# Connected apps

A page where a signed-in person sees what is connected to their account and takes it back: apps they let in through
the [identity provider](identity-provider.md), and [external logins](external-logins.md) they sign in with. The
library supplies the lists and the safe removal; the page is yours.

Both services trust the user you pass in. Take it from the session (`request.Identity.UserId`,
`request.Auth.GetCurrentUserAsync()`), never from a form or address. Keep the routes signed-in only, with `POST` and
CSRF for every removal (both are the default).

## Apps (identity provider add-on)

`AddIdentityProvider` registers `WebOidcConnectedApps`.

```csharp
var apps = await connected.ListAsync(request.Identity.UserId!, cancellationToken);
// apps[i]: ClientId, Name, Scopes, Permissions (the consent page's words), LastAuthorizedAt

await connected.RevokeAsync(request.Identity.UserId!, clientId, cancellationToken);
```

An app is listed while the user has approved it or an authorization of it is running (which covers your own apps with
`RequireConsent = false`). `RevokeAsync` forgets the approval and revokes every authorization: refresh tokens and
opaque access tokens stop at once, realtime connections opened with them are closed, and the app has to ask again.
**An app with `RequireConsent = false` is not kept out**: it can send the user to the authorize address and get new
tokens without a question, as long as the user is signed in (or once they sign in again). Disconnecting it only ends
what is running now, so leave such apps off the page or show them without a disconnect button; to shut one out, remove
its client registration.
An API that checks JWT access tokens on its own accepts one until it expires (5 minutes by default); use
introspection or a sensitive scope where that is too long. Revoking does not call the app's back-channel logout
address: that is about signing out.

## External logins

`WebExternalLogins` is always registered. The user store must implement
`IWebUserExternalLoginStore.ListExternalLoginsAsync` (the in-memory and database stores do; a store of your own that
does not throws `NotSupportedException`).

```csharp
var logins = await externalLogins.ListAsync(user, cancellationToken);
// logins[i]: Provider, DisplayName, CanRemove

var removed = await externalLogins.RemoveAsync(user, provider, allowLast: false, cancellationToken);
```

`RemoveAsync` refuses to take away the last way to sign in (`weblogic.auth.last_sign_in_method`): the user needs a
password, a passkey or another provider the site still registers. It looks again after removing and puts the link back
if two removals at once would have left nothing. Pass `allowLast: true` if your site can also sign people in by
e-mailed link.

It changes the user's security stamp, so sessions (also those started with the removed login) and pending account
links end. Keep the current session by refreshing it, after reading the user in the same request:

```csharp
var user = await request.Auth.GetCurrentUserAsync(cancellationToken);
// ...
if ((await externalLogins.RemoveAsync(user, provider, allowLast: false, cancellationToken)).IsSuccess)
    await request.Auth.RefreshAsync(cancellationToken);
```

Adding and removing a login both change how one signs in, so require a recent sign-in for both. Otherwise whoever
finds an unattended session can attach their own external account and keep access.

```csharp
builder.MapPage("/account/apps/unlink", UnlinkAsync, "POST").RequireRecentSignIn(TimeSpan.FromMinutes(15));
```

For adding one, start the challenge from a `POST` (CSRF) after a recent sign-in, note that in the session, and call
`flow.LinkAsync` in the callback only when the note is there and the sign-in is still recent. `LinkAsync` checks
neither. A plain form post that `RequireRecentSignIn` refuses gets a `401`, so the sample checks
`request.Identity.AuthenticatedAt` itself and redirects to the sign-in page.

The Showcase sample has the whole page (`samples/Showcase/Accounts/ConnectedPages.cs`).
