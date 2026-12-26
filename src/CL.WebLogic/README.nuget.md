# CodeLogic.WebLogic

Web application toolkit for [CodeLogic](https://github.com/zyntal-com/CodeLogic) 5.0.

- Real ASP.NET Core endpoints for pages, APIs, fragments and SSE — mixes freely with minimal APIs
- An ordered, extensible security pipeline (proxy trust, hosts, HTTPS, IP rules, reputation, rate
  limits, authentication, policy authorization, CSRF, response hardening, audit)
- Auth flows: password sign-in with lockout, passkeys (WebAuthn, verified in-house), TOTP 2FA with
  recovery codes, magic links, API keys,
  bearer tokens, external providers, tenants — on stores your app supplies
- Template engine with context-aware encoding, CSP nonces, Markdown and an HTML sanitizer
- Model-driven forms: validation, conditional fields, repeaters, wizards, uploads, anti-bot
- UI kits: one JSON file marks up forms, toasts, dialogs and widgets for your CSS framework. No framework is built in;
  ready files for 17 of them (Bootstrap 4 to 6, Tailwind CSS, daisyUI, Bulma, UIkit and more) are in the repository
  ([guide](https://zyntal-com.github.io/CL.WebLogic2/guides/ui-kits.html))
- Widgets, dashboards, realtime (SSE / WebSocket), output and fragment caching, API explorer
- Plugins contribute routes, forms, widgets, templates and UI kits; cluster-mode startup checks
- A vanilla JS client runtime with no dependencies

```csharp
var builder = WebApplication.CreateBuilder(args);
builder.AddCodeLogicWebLogic(web =>
{
    web.UseUserStore<MyUserStore>().UseSessionStore<MySessionStore>();
    web.AddForm<ContactForm>();
    web.AddContributor<SitePages>();
});

var app = builder.Build();
app.UseCodeLogicWebLogic();
app.MapCodeLogicWebLogic();
await app.RunAsync();
```

WebLogic is a toolkit: it ships contracts and helpers, and your application owns persistence.
Routes require sign-in unless they opt out. No third-party dependencies beyond CodeLogic.*.

- Docs: https://zyntal-com.github.io/CL.WebLogic2/
- Source and samples: https://github.com/zyntal-com/CL.WebLogic2
- Tests: [CodeLogic.WebLogic.Testing](https://www.nuget.org/packages/CodeLogic.WebLogic.Testing)
