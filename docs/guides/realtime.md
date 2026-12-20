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
| `Internal` | Holders of `realtime.internalPermission` (operator dashboards) |

In multi-tenant apps use `PublishToTenantAsync(tenantId, ...)`: the event only reaches connections of
that tenant, whatever the audience. Envelopes carry a type, an optional channel, data, an id and a
timestamp; clients can subscribe to channels.

## Bridging CodeLogic events

```csharp
web.BridgeEvent<UserRegisteredEvent>("site.member-joined",
    _ => WebRealtimeAudience.Public,
    _ => new { message = "A new member just joined." });
```

Contributors and plugins can bridge too (`b.BridgeEvent<T>(...)`); the bridge is removed with them.
Choose the data deliberately: only what the audience may see.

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

- Connections are re-grouped on sign-in, sign-out and permission changes; signing out closes the user's
  connections.
- A connection opened by a signed-in session ends with that session: a revoked device, an evicted or
  expired session closes it at once on the same node (`SessionEndedEvent`) and within
  `realtime.sessionCheckSeconds` (30) on every other node, which look the session up in the shared
  session store. Tickets carry the session too.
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
  without client IPs.

## Receiving messages

WebSocket clients can send messages. Handle them with an `IWebRealtimeReceiver`
(`web.UseRealtimeReceiver<T>()`); treat every message as untrusted input and check
`connection.Identity` before acting.

## Several nodes

The hub delivers to connections on its own node. Supply an `IWebRealtimeBackplane`
(`web.UseRealtimeBackplane<T>()`: `PublishAsync` + `Subscribe`) on Redis, a database queue or your
message bus, and every node delivers every event. See the [cluster scenario](../scenarios/cluster.md).
