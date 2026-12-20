# Security model

What WebLogic protects, with what, and where your application has to take over.

## Defaults

| Threat | Default protection |
|---|---|
| Forgotten authorization | Every route requires sign-in unless `AllowAnonymous()`; unknown policy names deny |
| CSRF | Synchronizer token on every unsafe request, plus Fetch Metadata and Origin checks (this site's origins, and a credentialed CORS policy's origins on its own routes only) |
| XSS in templates | Context-aware encoding decided at parse time; dangerous contexts rejected; URL scheme policy |
| XSS in user HTML / Markdown | Own allowlist sanitizer and Markdown renderer; raw HTML encoded |
| XSS in the client | No untrusted `innerHTML`; swapped scripts and inline handlers do not run; strict CSP with nonce; Trusted Types enforced |
| Session fixation / theft | `__Host-` cookies, HttpOnly, SameSite=Lax, Secure; id rotated on sign-in/out; tokens stored hashed |
| Credential stuffing | PBKDF2 600k, per-login back-off, lockout, per-IP cap, one attempt at a time per login, generic errors |
| Account enumeration | Constant work for unknown users; reset/magic-link requests answer the same |
| 2FA bypass / replay | Pending second factor is a separate session stage; each TOTP step used once; attempts throttled |
| Phishing, passkey replay or cloning | Passkey assertions are bound to the origin and RP id; each challenge is sealed and single-use; signatures are verified against the stored key; a counter that goes backwards refuses the sign-in |
| Lockout abuse via passkeys | Failed passkey attempts are throttled per credential and IP but never count towards account lockout (credential ids are not secret) |
| Link token abuse | DataProtection, purpose, expiry, bound to the security stamp, single-use, mail rate-limited per address |
| Account pre-hijacking | Magic-link confirmation of a never-confirmed address drops the pre-set password |
| Stale sessions | Security stamp checks end other sessions after password/2FA/e-mail changes |
| Open redirects | `GetSafeReturnUrl`, local-only redirect results and client commands |
| Host header / proxy spoofing | Allowed hosts; forwarded headers only from configured proxies; canonical URL from config |
| Clickjacking, sniffing, leaks | `frame-ancestors`, COOP/CORP, nosniff, referrer and permissions policy, `no-store` when signed in |
| Cache leaks | Output cache refuses signed-in visitors, session cookies, set cookies and CSRF use; varies by tenant |
| Resource exhaustion | Body and field limits, bounded rate-limit and throttle stores, bounded Markdown scanning, regex timeouts, realtime limits |
| Cross-user data in widgets/dashboards | Owner resolved on the server; settings keyed by owner and instance; placement access enforced |
| SSRF in form lookups | Absolute allowlisted hosts only |
| SSRF in webhooks, back-channel logout, crawler ranges | `weblogic-outbound` / `weblogic-bots` clients: https, public addresses only (checked at connect time, after DNS), no redirects, never through a proxy |
| Upload abuse | Size/count/extension limits, magic-byte detection, image header checks, random stored names |
| Insecure production setup | Startup refuses in-memory security stores, the outbox notifier, and (cluster mode) node-local stores |

## Your responsibilities

- **Resource authorization.** Policies decide who may call a route; whether user A may edit order 42 is
  your handler's decision (`Require(IWebAuthorizationRequirement)` helps).
- **Store correctness.** Atomic failure counting, atomic recovery-code consumption, session deletion
  per user, optimistic concurrency for dashboards.
- **Secrets and keys.** DataProtection key ring, pepper, IP hash key, SMTP credentials.
- **Data you publish.** Realtime payloads, bridged events and widget output reach whoever the audience
  says; send only what they may see.
- **Input you accept.** Widget parameters, realtime messages from clients and query strings are untrusted.

## Known limits

- Build-time compiled templates are executable application code and should come only from trusted
  build inputs. The active theme source must still be present and match exactly; changed source is
  rendered by the runtime compiler. Compiling a template does not make an untrusted theme safe.

These are documented trade-offs, not open bugs:

- **Crawler verification.** robots.txt and `Content-Signal` are requests that well-behaved crawlers follow. Crawlers
  without published ranges or reverse DNS (ClaudeBot, CCBot…) cannot be verified and count as ordinary visitors;
  only a crawler User-Agent from a public address that is provably someone else's is refused. Reverse DNS that times
  out or is over the lookup cap leaves the request unverified, never refused.

- **Endpoints outside WebLogic.** Minimal APIs, controllers and middleware you add yourself pass the request-level
  stages, the body limit and (when WebLogic cookies were sent) the CSRF check, and get hardened responses, but
  WebLogic's authorization stage only knows WebLogic routes. Protect them with ASP.NET authorization (the `WebLogic` scheme carries the identity) or map
  them through a contributor.
- **Realtime tickets** are valid for `realtime.ticketSeconds` (60 s) and open one connection each; do not
  log them while they are unused.
- **`|js`** only encodes for a `'…'` or `"…"` JavaScript string; outside quotes, and anywhere inside a
  `` `…` `` template literal, the template is rejected. The quote tracker skips `//` and `/* */`
  comments but not regex literals, so keep quotes out of a regex that comes before a `|js` value. For
  data, prefer `<script type="application/json">{model:data|json}</script>` and read it with
  `WebLogic.dom.readJson`.
- **Legacy password hashes.** Unknown users cost one hash with the current settings. Users whose stored
  hash uses older (cheaper) settings verify faster until they sign in once and are upgraded; timing can
  therefore tell such accounts apart. Force-rehash or reset old accounts if this matters.
- **In-memory throttles are per node and bounded** (100,000 logins / addresses). A flood of distinct
  logins can evict an entry and reset its back-off; account lockout (in your user store) still applies.
  Use a shared `IWebLoginThrottle` for clusters or stricter guarantees.
- **Registration and unproven addresses.** Registration says when a user name or e-mail is taken, which
  tells an attacker the address has an account (rate-limit the form). A password set at registration
  survives e-mail verification, so someone who registers another person's address keeps a working
  password if that person clicks the verification link. Require a confirmed e-mail before sign-in
  (`auth.requireConfirmedEmail`), word the verification mail "ignore this if you did not sign up", or
  register password-less and let the magic link (which drops any earlier password) prove the address.
- **Bearer-token realtime connections.** Session and API-key connections close when the session ends or
  the key is revoked, every connection of a user closes when their security stamp changes (password, e-mail,
  passkey, two-factor), and connections opened with a token of the identity provider add-on close when its grant is
  revoked (`WebGrantRevokedEvent`). Every connection ends when its token expires (`WebIdentity.ExpiresAt`, from
  `exp`), and its groups and permissions are resolved again every `realtime.sessionCheckSeconds`. A token revoked
  before it expires by another custom bearer validator is not noticed until then, unless the validator sets the
  `grant_id` claim and publishes that event. A lockout on another node closes connections within that check only when
  the lockout also ends the user's sessions.
- **Egress proxies.** The guarded outbound clients (`weblogic-outbound`, `weblogic-bots`) never use a proxy, not
  even the system one or `HTTPS_PROXY`: through a proxy the public-address check would only see the proxy. A host
  that can only reach the internet through a proxy has to replace the handler itself
  (`services.AddHttpClient(WebOutboundSender.HttpClientName).ConfigurePrimaryHttpMessageHandler(...)`), and the
  proxy then has to refuse internal addresses. OIDC metadata (`WebOidcMetadata`) and external-login clients call
  URLs from your configuration, not from users, and do use the proxy.
- **Sanitizer class prefixes.** `|sanitize` drops `class` except names with an allowed prefix (`language-` by
  default). Do not allow a prefix your CSS framework uses (`btn`, `position-`, `stretched-`).
- **Country allow-lists fail open** when GeoIP is missing or a lookup fails, unless
  `security.ipRules.refuseUnknownCountry` is on. Readiness reports unhealthy while country rules are configured
  and GeoIP is missing.
- **Compression and ETags** skip personal responses. `AllowPersonalCompression()` is an explicit BREACH
  trade-off for that route. ETags hash the uncompressed body and are weak (`W/"…"`), so one tag
  honestly covers the Brotli, gzip and identity forms of a response.
- **CSRF and `SameSite=Lax`.** The token is the protection; Lax cookies are defence in depth. Routes
  marked `AllowCrossSitePost()` (webhooks) must authenticate the sender themselves, for example with a
  signature (`WebWebhookVerifier`, see [Webhooks](security-pipeline.md#webhooks)). Its timestamp window
  limits replays but does not make delivery exactly-once; de-duplicate event ids where that matters.

## Reporting a vulnerability

Please report security issues privately via GitHub security advisories on the repository rather than
in public issues.
