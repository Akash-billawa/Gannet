# Torrent v1 — Implementation Pass 15: Engine Notifications

Date: 2026-11-12
Status: **IN PROGRESS / NOT RELEASE READY**

Pass 15 adds a verified authenticated WebSocket notification transport to the owned aria2 engine and validates it with a real binary test.

## Implemented now

Added `src\Gannet.Core\Engine\Aria2EngineNotifications.cs`:

- `Aria2EngineNotification` connects to the existing engine WebSocket endpoint at `/jsonrpc`.
- loopback-only WebSocket connection;
- explicit ownership and disposal;
- cancellation via `CancellationToken`;
- malformed messages are ignored;
- notifications are exposed as `NotificationReceived(method, node)`.

String-formatted `http/https` endpoint is converted to `ws/wss`.

`aria2.onBtDownloadComplete` / `aria2.onDownloadComplete` are not called as RPC methods. They are handled only as inbound notifications after connection.

## Real bundled engine verification

Added xunit test:
- `Aria2EngineTests.JsonRpcWebSocket_ReceivesNotificationsFromRealEngine`

Verified against:
```text
aria2 version 1.37.0
SHA-256: BE2099C214F63A3CB4954B09A0BECD6E2E34660B886D4C898D260FEBFE9D70C2
```

Observed from real engine:
- `Aria2Engine` starts once as an owned loopback JSON-RPC process.
- `Aria2EngineNotification` connects to the same engine.
- Submitting a controlled HTTP job through `aria2.addUri` emits notifications.
- Listener receives at least one notification from the actual binary.
- RPC still works normally alongside the WebSocket listener.

Core suite now: **642/642 passing**.

## What remains not verified end-to-end

- BitTorrent payload completion `aria2.onBtDownloadComplete` semantics.
- BitTorrent seeding completion `aria2.onDownloadComplete` semantics.
- No controlled local BitTorrent swarm fixture was created.
- No selected-file completion notification has been wired to torrent rows yet.
- No durable outbox for completion notifications has been implemented.
- No notification reconnection/double-listener stress test exists.
- No full app restart after seeding completion was run.

## Evidence of scope status

- WebSocket transport: **PASS** (real binary)
- Notifications received from real engine: **PASS**
- onBtDownloadComplete handling: **FAIL/NOT VERIFIED**
- onDownloadComplete handling: **FAIL/NOT VERIFIED**
- Durable notification outbox: **FAIL**
- Payload/seeding lifecycle integration into Gannet rows: **FAIL**
- AT-01 through AT-14: **NOT RUN**
