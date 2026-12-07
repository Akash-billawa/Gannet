# Gannet architecture

Gannet is a per-user Windows desktop download manager split into three main runtime components: `Gannet.Shell` provides the WPF presentation layer and application orchestration, `Gannet.Core` implements the download engines, policies, security guards, and durable persistence, and `Gannet.Host` acts as the stdio native-messaging bridge for the browser connector.

## Diagram

```mermaid
flowchart LR
    Ext["Browser extension (MV3)"] -->|"native messaging over stdio"| Host["Gannet.Host"]
    Host -->|"SID-scoped named pipe (Gannet.Capture.<UserSID>)"| Shell["Gannet.Shell"]
    Host -.->|"loopback stream bridge (127.0.0.1)"| Shell
    Shell --> Core["Gannet.Core"]
    Shell -->|"YouTube / streaming"| YtDlp["yt-dlp.exe child process"]
    Core -->|"loopback JSON-RPC"| Aria2["aria2c.exe child process"]
    Core -->|"DASH mux / audio extract"| FFmpeg["ffmpeg.exe child process"]
    Core --> Store["Local stores and journal (%LOCALAPPDATA%\\Gannet)"]
    Installer["Gannet.Installer"] -->|"deploys per-user"| Staged["Staged app payload (%LOCALAPPDATA%\\Programs\\Gannet)"]
```

## Projects

| Project | Target framework | Role |
| --- | --- | --- |
| `Gannet.Core` | `net10.0` | Engine, models, policies, persistence, protocols, torrent logic |
| `Gannet.Core.Tests` | `net10.0` | Unit and integration tests, loopback servers, crash harness |
| `Gannet.Harness` | `net10.0` | Test servers and child-process crash/resume harness |
| `Gannet.Shell` | `net10.0-windows10.0.19041.0` | WPF desktop application |
| `Gannet.Host` | `net10.0` | Native messaging host for the browser connector |
| `Gannet.Installer` | `net10.0-windows` | Per-user installer |
| `Gannet.Installer.Tests` | `net10.0-windows` | Installer transaction and rollback tests |
| `Gannet.Shell.Tests` | `net10.0-windows10.0.19041.0` | Shell wiring, update and UX tests |

## Runtime flows

### Download lifecycle

`Gannet.Shell` (`DownloadManager`) probes the source URL and routes each job to the matching backend: HTTP, HTTPS, and FTP transfers run via `SegmentedDownloader` or `HybridDownloadRouter`, DASH and HLS streams run via `DashDownloader` and `HlsDownloader` (with `DashMuxer` invoking `ffmpeg.exe` when available), and YouTube or streaming captures launch `yt-dlp.exe` directly from `Gannet.Shell`. Transfers write into partial files alongside per-download JSON journals and post-write checkpoints before completion verification and Mark-of-the-Web tagging (`MotwWriter`).

### Browser capture handoff

The browser extension (`extension/background.js`) communicates with `Gannet.Host` (`com.gannet.host`) over stdio using 4-byte little-endian length-prefixed UTF-8 JSON frames. `Gannet.Host` enforces `NativeMessagingOriginPolicy` using `%LOCALAPPDATA%\Gannet\extension-ids.json`, sanitizes URLs, cookies, and headers, and forwards capture requests to `Gannet.Shell` over the SID-scoped `Gannet.Capture.<UserSID>` named pipe, launching `Gannet.Shell.exe` if it is not running. For browser-streamed payloads (`gannet-stream-open`, `chunk`, and `finish`), `Gannet.Host` relays chunks to `Gannet.Shell`'s loopback `BrowserStreamServer` using the port and token recorded in `%LOCALAPPDATA%\Gannet\stream-bridge.json`.

### Torrent/metadata via aria2

BitTorrent and magnet jobs run through `aria2c.exe` child processes launched by `Gannet.Core` (`Aria2Engine`) and managed by `SharedAria2Engine` in `Gannet.Shell` over authenticated loopback JSON-RPC (`http://127.0.0.1:<port>/jsonrpc` with a random per-session `--rpc-secret`). `SharedAria2Engine` isolates `Torrent` (`torrent-engine.session`) and `Http` (`http-engine.session`) slots in separate `aria2c.exe` processes, while `MagnetMetadataProbe` spawns an ephemeral `--bt-metadata-only=true` probe or queries the engine to list files before payload download. Upon completion, `BitTorrentDownloader.VerifyPayloadSelection` verifies selected file paths and sizes against the torrent metadata.

### Persistence and recovery journal

`Gannet.Core` (`AtomicJsonStore`, `CheckpointJournal`, `RecoveryCoordinator`) maintains SHA-256-checksummed JSON stores (`settings.json`, `downloads.json`, `queues.json`, `schedules.json`, `categories.json`, `proxies.json`) in `%LOCALAPPDATA%\Gannet\state` alongside `.bak` backups and an append-only CRC32-verified NDJSON journal (`checkpoints.ndjson`). On startup, `RecoveryCoordinator` validates stores, quarantines corrupt files under `corrupt\`, replays checkpoints, pauses interrupted downloads for safe resume, and records clean exits via `schema_meta.json`. Per-download `DownloadJournal` files, DPAPI-protected `.torrent` descriptors (`TorrentDescriptorStore`), and the SQLite WAL event log (`TorrentJournal` at `journal\observer-journal.db`) supplement crash recovery and auditing.

## Data and storage

Gannet is local-first with no account, cloud sync, or telemetry endpoint; all user state resolves through `ProfileRoot` to `%LOCALAPPDATA%\Gannet` in production (or an isolated temporary directory when `--test-mode` is active). Key stored artifacts include:

- **Application state and configuration:** `settings.json`, `downloads.json`, and versioned stores under `state\` (`checkpoints.ndjson`, `schema_meta.json`), `backups\`, and `corrupt\`.
- **Journals and torrent state:** `journal\` (including `observer-journal.db` in SQLite WAL mode and per-download resume journals/descriptors), `sessions\` (`torrent-engine.session`, `http-engine.session`, `aria2-session.txt`), and `cache\metadata\`.
- **Browser integration and diagnostics:** `com.gannet.host.json`, `extension-ids.json`, `stream-bridge.json`, `grabber\`, and redacted rolling logs under `logs\`.
- **Secrets at rest:** credentials and tracker URLs/descriptors are encrypted per Windows user via DPAPI (`DpapiCredentialVault`, `SecretProtector`, `TorrentDescriptorStore`).
- **Program files vs. user data:** `Gannet.Installer` stages the application binaries (`app\`, `host\`, `connector\`, and shared runtime) under `%LOCALAPPDATA%\Programs\Gannet` while preserving `%LOCALAPPDATA%\Gannet` across upgrades and reinstalls.

## See also

- [Developer guide](DEVELOPING.md)
- [Install guide](INSTALL.md)
- [Project README](../README.md)
