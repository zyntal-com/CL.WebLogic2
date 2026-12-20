# Realtime

WebLogic pushes events to browsers over **server-sent events** (`/_weblogic/realtime/sse`) or
**WebSocket** (`/_weblogic/realtime/ws`), with its own hub, written on the shared framework.

## Publishing

```csharp
public sealed class OrderNotifier(WebRealtimeHub hub)
{
    public Task OrderShippedAsync(Order order, CancellationToken ct) =>
        hub.PublishAsync("order.shipped", new { order.Id, order.Number }, WebRealtimeAudience.User(order.CustomerId), cancellationToken: ct);
}
```

| Audience | Who receives it |
|---|---|
| `Public` | Everyone connected (anonymous included, if `realtime.allowAnonymous`) |
| `Authenticated` | Signed-in connections |
| `Group(name)`, `Permission(name)` | Members of a group / holders of a permission |
| `User(id)` | Every connection of one user |
| `Tenant(id)` | Connections of one tenant |
| `Internal` | Holders of `realtime.internalPermission` (operator dashboards); without a tenant (see below) |

In multi-tenant apps use `PublishToTenantAsync(tenantId, ...)`: the event only reaches connections of
that tenant, whatever the audience. A message published without a tenant (`PublishAsync`) reaches every tenant,
except for `Internal`: framework notices such as `weblogic.config.*` and host-level request summaries only reach
operators without a tenant, never a tenant's owner who happens to hold `*`; `PublishToTenantAsync(t, ..., Internal)`
reaches that tenant's operators.

A connection's tenant is its identity's. Anonymous visitors belong to the tenant of the host they connected to, so
`PublishToTenantAsync(t, ..., Public)` reaches them. A signed-in identity of another tenant than the host's (or
without one on a tenant's host) fails the same-tenant rule and connects as an anonymous visitor of the host's tenant. Envelopes carry a type, an optional channel, data, an id and a
timestamp; clients can subscribe to channels.

## Bridging CodeLogic events

```csharp
web.BridgeEvent<UserRegisteredEvent>("site.member-joined",
    _ => WebRealtimeAudience.Public,
    _ => new { message = "A new member just joined." });
```

Contributors and plugins can bridge too (`b.BridgeEvent<T>(...)`); the bridge is removed with them.
Choose the data deliberately: only what the audience may see.

A bridged event goes to every tenant unless you say which one it belongs to. In multi-tenant apps pass a tenant
selector, or `Group("admins")` means the admins of every tenant:

```csharp
web.BridgeEvent<OrderPlacedEvent>("orders.placed",
    _ => WebRealtimeAudience.Group("admins"),
    e => new { e.OrderId },
    tenant: e => e.TenantId);   // null for an event: every tenant
```

## The browser side

```js
document.addEventListener('wl:ready', ({ detail: wl }) => {
  wl.realtime.connect({ transport: 'sse', channels: ['orders'] });
  wl.realtime.subscribe('order.shipped', e => wl.ui.toast(`Order ${e.data.number} shipped`, 'success'));
});
```

With `realtime.clientAutoConnect` the client connects on page load. It reconnects with back-off and
resumes from `Last-Event-ID`; the replay buffer only replays events the connection's audience may see.

## Security

- A connection's rights are captured when it opens and re-checked while it is open: every
  `realtime.sessionCheckSeconds` (30) the groups and permissions of each signed-in connection are resolved again, as
  for a request (the session as stored, the API key as stored, the `IWebPermissionResolver`), and a connection whose
  rights changed closes; the client reconnects and gets the new ones. The resolver runs outside a request there, so
  it must answer from the identity alone (not from `IHttpContextAccessor`), or connections close every round.
  Signing out, a lockout and deleting the user close the user's connections at once.
- A connection opened with a bearer token (or a ticket minted from one) ends when the token expires (`exp`), even
  before `realtime.maxConnectionMinutes`.
- A connection opened by a signed-in session ends with that session: a revoked device, an evicted or
  expired session closes it at once on the same node (`SessionEndedEvent`) and within
  `realtime.sessionCheckSeconds` (30) on every other node, which look the session up in the shared
  session store. Tickets carry the session too: a ticket whose session has ended opens nothing.
- A connection opened with an API key (or a ticket minted from one) closes when the key is revoked: at once on
  the node that revoked it, and within `realtime.sessionCheckSeconds` on the others, which look the key up in
  the key store. A ticket whose key was revoked opens nothing.
- A changed security stamp (password, e-mail, passkey or two-factor change) closes all of the user's connections
  (`SecurityStampChangedEvent`). A connection opened with an OAuth token whose identity has a `grant_id` claim (the
  identity provider add-on sets it) closes when that grant is revoked (`WebGrantRevokedEvent`), and on other nodes
  within `realtime.sessionCheckSeconds`: the add-on registers an `IWebRealtimeGrantCheck` that asks the grant store.
- `realtime.maxConnectionsPerClient` counts IPv6 clients per network prefix
  (`security.rateLimits.ipv6PrefixLength`, a /64 by default), like the rate limits.
- WebSocket upgrades check `Origin` against the site's origins (`PublicBaseUrl`, `siteOrigins`) and
  `realtime.allowedOrigins`.
- Cross-origin clients get a short-lived ticket from `/_weblogic/realtime/ticket` (60 s by default,
  `realtime.ticketSeconds`). A ticket opens one connection: fetch a new one for every connection, reconnects
  included. Tickets are spent through `IWebOneTimeUseStore` (shared in a cluster).
- Limits: total connections, connections per client, per-connection queue (slow consumers are dropped),
  maximum connection time.
- `realtime.broadcastRequests` (off by default) streams request summaries to the `Internal` audience,
  without client IPs: a tenant's requests to that tenant's operators, the rest to operators without a tenant.
- A lookup that fails during a check (store unreachable, a timeout) keeps the connections it concerns until the next
  round; the other checks of that round still run.
- A client that resumes with `Last-Event-ID` gets each message once, also one published while it was connecting.

## Receiving messages

WebSocket clients can send messages. Handle them with an `IWebRealtimeReceiver`
(`web.UseRealtimeReceiver<T>()`); treat every message as untrusted input and check
`connection.Identity` before acting.

## Several nodes

The hub delivers to connections on its own node. Supply an `IWebRealtimeBackplane`
(`web.UseRealtimeBackplane<T>()`: `PublishAsync` + `Subscribe`) on Redis, a database queue or your
message bus, and every node delivers every event. See the [cluster scenario](../scenarios/cluster.md).
