# Configuration

WebLogic is a CodeLogic library. Its settings are one config section, `weblogic`, stored at
`{FrameworkRoot}/Libraries/CL.WebLogic/config.weblogic.json` (camelCase, enums as camelCase strings).
CodeLogic creates the file with every default on first run; you only keep the values you change.

```json
{
  "siteName": "My Site",
  "publicBaseUrl": "https://www.example.com",
  "security": {
    "loginPath": "/account/login",
    "hosts": { "allowedHosts": ["www.example.com"], "redirectToCanonical": true },
    "https": { "enforce": true },
    "forwardedHeaders": { "enabled": true, "trustedProxies": ["10.0.0.5"] }
  },
  "auth": {
    "requireConfirmedEmail": true,
    "passwords": { "pepper": "<long random secret>" },
    "twoFactor": { "issuer": "My Site" }
  },
  "uiKit": "plain",
  "realtime": { "clientAutoConnect": true }
}
```

## Sections

| Section | What it controls |
|---|---|
| `siteName`, `publicBaseUrl` | Display name; the canonical URL for e-mail links, redirects and cookies. Never derived from the `Host` header. |
| `siteOrigins` | Other origins of this same site (`https://www.example.com`, an admin subdomain). With `publicBaseUrl`'s origin they are trusted for CSRF, passkeys and realtime. https only (`http://localhost` for development). Other applications get a CORS policy (`web.AddCorsPolicy`). |
| `theme` | Theme source (`local`, `git`, `storage`), Git credentials (token variable, deploy key), folders, asset prefix and extensions, template engine, change checks |
| `security` | Disabled stages, login path, probe paths and the sub-sections below |
| `security.forwardedHeaders` | Off by default. Trusted proxies/networks, forward limit, `X-Forwarded-Prefix` |
| `security.hosts` | Allowed hosts, redirect to the canonical host |
| `security.https` | Redirect to HTTPS, HSTS |
| `security.ipRules` | Allow/deny CIDRs, allow/deny countries (CL.NetUtils GeoIP), `refuseUnknownCountry` (an allow-list refuses clients whose country cannot be looked up; off = they get in), provider cache time |
| `security.reputation` | DNS blocklists (CL.NetUtils), blocking or background mode |
| `security.rateLimits` | Global per-client limit, named policies (`login`, `api` and `forms` always exist; list one to change it), tracked-key bound, IPv6 prefix length |
| `security.limits` | Default body size and form field count |
| `security.session` | Cookie name, idle and absolute timeouts, "remember me" timeouts, sessions per user, touch interval, IP binding |
| `security.csrf` | Header and field names, pre-session cookie, trusted origins |
| `security.headers` | CSP sources (incl. media, worker, manifest, form actions), report-only, report-uri / report-to, frame ancestors, referrer, permissions, COOP/CORP, `no-store` when signed in |
| `security.audit` | Audit on/off, all requests or rejections only, IP hash key, queue size |
| `auth` | Confirmed e-mail requirement, stamp check interval, and the sub-sections below |
| `auth.passwords` | PBKDF2 iterations, pepper, length limits |
| `auth.lockout` | Failures before lockout, lockout minutes, per-login back-off, per-IP cap |
| `auth.twoFactor` | Issuer, recovery code count, minutes allowed for the second step |
| `auth.passkeys` | On/off, RP id and name, allowed origins, timeout, touch-only security keys as second factor, attestation, passkeys per user ([Passkeys](passkeys.md)) |
| `auth.tokens` | Lifetimes and paths of reset, verification, magic-link and e-mail-change links |
| `auth.apiKeys` | On/off, header name, last-used touch interval |
| `auth.trustedHeader` | Sign-in from a fronting proxy (oauth2-proxy and similar), headers and shared secret |
| `auth.notifications` | From address/name, outbox folder (development), mail template prefix, new-device e-mails (compared by browser and system family) |
| `uiKit` | How forms, toasts, dialogs and widgets are marked up: `plain` or a kit the application or a plugin registered ([UI kits](ui-kits.md)) |
| `forms` | Honeypot, submit timing, upload limits and extensions, lookup host allowlist |
| `client` | Client on/off, module or classic script, partial navigation, redirect to sign in again |
| `realtime` | On/off, anonymous access, WebSockets, replay, connection limits, allowed origins, tickets |
| `cache` | Output cache on/off, default lifetimes, fragment cache size, page/API ETags (`eTags`, off) and their buffer limit |
| `outbound` | Server-to-server notifications (back-channel logout, webhooks): `maxQueue`, `maxAttempts`, `timeoutSeconds`, `breakerFailures`, `breakerSeconds` |
| `bots` | robots.txt presets for AI crawlers (`aiTraining`, `aiSearch`, `aiUserFetch`, `contentSignals`), crawler verification (`verify`, `refuseFakeCrawlers`, `verifiedPermitsPerMinute`, `catalogPath`, `rangeRefreshHours`, `dnsTimeoutMilliseconds`, `maxConcurrentDnsChecks`), `markdownForAcceptHeader` ([Search engines and AI crawlers](bots.md)) |
| `performance` | Speculation Rules (`speculationRules`, `speculationEagerness`, `speculationExclude`), preload `Link` headers (`preloadHints`, `maxPreloadHints`), CDN `Cache-Tag`/`Surrogate-Key` (`cdnCacheTags`), `staleWhileRevalidateSeconds` ([Performance](performance.md#browser-and-cdn-hints)) |
| `compression` | Brotli/gzip response compression (off), level, extra MIME types; personal responses are never compressed ([Caching](caching.md)) |
| `localization` | Off by default. Default and supported cultures, sources (query, cookie, `Accept-Language`), cookie, switch path, theme text folder ([Localization](localization.md)) |
| `explorer` | Explorer in Development / in production (with a permission) |
| `maintenance` | Off by default: `enabled`, `retryAfterSeconds`, `allowGroups`, `allowPermissions`, `allowPaths` ([Maintenance mode](maintenance.md)) |
| `cluster` | Cluster mode validation, contracts allowed to stay node-local |

Every property carries a description in the code (`[ConfigField]`), and CodeLogic tooling shows them.
Secrets (`passwords.pepper`, `audit.ipHashKey`, `trustedHeader.secret`) are marked secret.

## Live reload

WebLogic implements CodeLogic's `IConfigReloadable`. When the file changes, the new configuration is
validated and applied atomically: request-time settings (headers, limits, policies, timeouts) take
effect on the next request. Settings marked *requires restart* (stage list, cookie names, cluster
mode, ...) are reported (`WebLogicRestartRequiredEvent`, readiness health shows `restartPending`) and
take effect after a restart. Disabled security stages are fixed at startup on purpose, so a reload
can never switch off authorization or CSRF protection.

## Settings in code

Anything that is code rather than data is registered on the builder:

```csharp
builder.AddCodeLogicWebLogic(web =>
{
    web.AddAuthorizationPolicy("editors", p => p.RequireAnyGroup("editor", "admin"));
    web.AddOutputCachePolicy("pages", p => p.Tag("pages").Expire(TimeSpan.FromMinutes(5)));
    web.AddTemplateGlobals<SiteGlobals>();   // values every template can read
    web.AddSecurityStage<MyStage>();
});
```

The builder methods are listed in the API reference under `WebLogicBuilder` and the
`WebLogic*BuilderExtensions` classes.
