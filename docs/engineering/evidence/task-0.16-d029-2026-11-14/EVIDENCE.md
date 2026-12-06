# TASK 0.16 (D-029) — Evidence

Date: 2026-11-14 — Executor: OpenCode — Harness: `gannet-task-0.16-d029*`
Synthetic canaries only (never a real credential): `SYNTHETIC-PASSKEY-D029-query-cafe`, `SYNTHETIC-PASSKEY-D029-path-babe`.
Infohash `dd3e23700fc613bbbe7e4fd13e7c82fb0afc1435` (shared fixture), payload `gannet-payload-small.bin` SHA-256 `AA3019A6A8E779A939BB17DC47F8AC3BDB6DA4DAD7AD95A26EFF9A6487D431CD`.

## Isolated profiles (disposable, sentinel-validated, dedicated roots)

| Profile | Purpose | Result |
|---|---|---|
| `57a63952191238febb763558a945ad9d` | query-embedded canary, first cycle | PASS — payload SHA-256 match; all canaries absent; descriptors marker-protected; session 0 bytes |
| `178392551f78879d667c5ef2bf69e5bf` | path-embedded canary, written by pre-fix binary then migrated | PASS — relaunch with fix scrubbed plaintext (audit `migrated-tracker-secrets` x2); canaries NONE; restart OK |
| `0f03237115a8bc6821e87b4a38dbb0d4` | path-embedded canary, fresh with fix | PASS — payload SHA-256 match; path-embedded announce accepted (`left=65536 event=started`); canaries NONE |

## Verified behavior

- Protected descriptors round-trip byte-identical; infohash + private flag + announce-list preserved.
- Legacy plaintext descriptors re-protected on relaunch (atomic, idempotent).
- aria2 session file ends 0 bytes; sanitizer drops any credential-bearing lines (start + shutdown + startup).
- Payload-job magnet submitted credential-free (announce list still announces through metadata).
- Path-embedded (`/announce/<passkey>`) and query-embedded (`?passkey=`) trackers both work end-to-end (payload hash match, announce accepted).
- Restart after close: row restored as Completed; refresh dialog opens with decrypted magnet (read path verified).
- **Re-download after restart: NOT VERIFIED this session** — loopback BT probe announced but never completed metadata in repeated retries (the same probe instability observed throughout this campaign). No claim is made for that leg.

## Not touched

Production profile `%LOCALAPPDATA%\Gannet`: **all 17 tracked files byte-identical to the task-start baseline** at task end.
TASK 0.14/0.15 incident files preserved. No installer, no git operations, R-01 not actioned.
