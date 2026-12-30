# Maintenance mode

One switch closes the site: visitors get `503 Service Unavailable` with `Retry-After` and your themed error page,
health checks still answer, and the admins you name keep working. It is off until you turn it on, and needs no
restart either way.

## Turning it on

In `config.weblogic.json` (applied live):

```json
"maintenance": {
  "enabled": true,
  "retryAfterSeconds": 600,
  "allowGroups": [ "admins" ],
  "allowPermissions": [ "site.maintenance" ],
  "allowPaths": [ "/account/two-factor" ]
}
```

Or from code, for example from an admin page or a deploy job's endpoint:

```csharp
public sealed class MaintenancePages(WebMaintenanceMode maintenance) : IWebContributor
{
    public Task ContributeAsync(WebContributionBuilder builder, CancellationToken cancellationToken)
    {
        builder.MapPage("/admin/maintenance", async (r, ct) =>
        {
            var on = (await r.ReadFormAsync(ct))["on"] == "true";
            if (on)
                await maintenance.TurnOnAsync(TimeSpan.FromMinutes(10), ct);
            else
                await maintenance.TurnOffAsync(ct);
            return WebResult.Redirect("/admin");
        }, "POST").RequireGroups("admins");
        return Task.CompletedTask;
    }
}
```

The route is an ordinary one: require a group or permission, and keep CSRF on (it is by default). The maintenance
mode is on when the config says so **or** code turned it on; `TurnOffAsync` cannot undo `maintenance.enabled`.

## Who gets through

| Always open | |
|---|---|
| Probe paths (`security.probePaths`, by default `/_weblogic/health`) | so an orchestrator does not restart a healthy app |
| Theme, UI kit and client files | so the error page looks right |
| `/_weblogic/csrf` | the client needs a token to sign in |
| `security.loginPath` and everything below it | so an admin can sign in |

| Open when you say so | |
|---|---|
| `maintenance.allowPaths` | Path prefixes, matched on whole segments. Name the other steps of your sign-in (two-factor, recovery code, passkey and external provider routes); they do not start with the login path unless you put them there. |
| `maintenance.allowGroups` | Signed-in members of any of these groups |
| `maintenance.allowPermissions` | Signed-in users (or API keys) with any of these permissions |

With neither groups nor permissions listed, nobody gets through, signed in or not. Keep `allowPaths` to the sign-in
steps: everything below a listed path is open to everyone, subject only to its own access rules.

## What visitors see

Pages get the theme's `errors/503.html`, else `errors/error.html`, else a plain built-in page; `wait` in the model
holds the seconds of `Retry-After`. API and JSON callers get `application/problem+json`. The answers are
`Cache-Control: no-store`. Unknown addresses get 503 too, and anonymous visitors are not sent to sign in first.

```html
{layout:layouts/main}
<h1>Back soon</h1>
<p>We are doing maintenance. Please try again in a few minutes.</p>
```

## Things to know

- It is a security stage named `maintenance` (route level, just before `authorization`), so it covers minimal APIs
  and middleware added after `UseCodeLogicWebLogic`. Static files you serve before it are not covered.
- Realtime connections that are already open stay open; new ones get 503.
- Background jobs keep running. Stop them yourself if the maintenance is about the database.
- The switch code turns on is kept in memory: a restart turns it off, and each node of a cluster has its own. For a
  deployment, use the config setting, or keep the switch yourself:

```csharp
web.UseMaintenanceStore<MyMaintenanceStore>();   // IWebMaintenanceStore: GetAsync and SaveAsync
```

`GetAsync` is called on every request that is not always open (see below), so cache what it reads for a few seconds.
If it throws, the error is logged once and the state it last gave stays in force on that node (off when it never
answered); `maintenance.enabled` applies as usual, so use it when the store itself is what you are working on. With `cluster.enabled`, the
in-memory switch logs a warning when it is first used.
