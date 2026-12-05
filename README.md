# Gannet Download Manager

**Dives fast. Brings it back.**

Gannet is a Windows download manager with browser integration, media downloading
and BitTorrent support. It runs per user, needs no administrator rights, has no
account and sends no telemetry.

- **Product name:** Gannet Download Manager
- **Application identifier:** `gannet`
- **Desktop platform:** Windows 10 (build 19041 or later) and Windows 11, x64
- **Desktop runtime:** .NET 8
- **License:** GPL-3.0

[![Windows build and test](https://github.com/Akash-billawa/Gannet/actions/workflows/ci-security-i18n.yml/badge.svg)](https://github.com/Akash-billawa/Gannet/actions/workflows/ci-security-i18n.yml)

## Features

- **Segmented HTTP/HTTPS downloads** with resume, HTTP/2 preference, mirrors,
  rate limits, hourly quotas, and a crash-safe JSON journal.
- **Queues, scheduling, categories, profiles and rules**, with a resource
  watchdog and per-download connection limits.
- **Media downloading:** DASH/HLS manifests, segment probing and muxing,
  variant/audio/subtitle selection, direct audio extraction, a one-shot HLS DVR
  snapshot, and optional `yt-dlp` integration using captured browser cookies.
- **Other sources:** FTP (passive with active fallback, proxies), Metalink,
  IPFS gateways, magnet links, and ZIP/TAR/torrent preview.
- **BitTorrent** through a bundled aria2 engine: magnet metadata probes, payload
  selection, seeding, trackers, piece priority, and infohash-anchored session
  restore.
- **Browser integration:** a Chromium MV3 and Firefox connector using a native
  messaging host, automatic download takeover, a context-menu handoff, a page
  media panel, and cookie/User-Agent/Referer handoff for authenticated URLs.
- **Localisation:** English, Spanish, German, French and Russian UI catalogs.
- **Safe defaults:** DPAPI-protected secrets at rest, loopback-only engine RPC
  with a per-session secret, redirect and path guards, and Mark-of-the-Web
  handling.

## Supported platforms

| Surface | Support |
| --- | --- |
| Gannet desktop app | Windows 10 build 19041+ / Windows 11, x64 |
| Browser connector | Chrome, Edge, Opera, Brave, Vivaldi (Chromium MV3); Firefox 128+ |
| Android app | Android 10 (API 29)+ — separate Flutter app in `android-app/` |

The desktop app is Windows-only. The `Gannet.Core` library targets `net8.0`, but
the shell, installer and browser host are Windows components.

## Screenshots

The source repository does not bundle screenshots.

## Architecture overview

Gannet is one long-lived desktop application. The download engine, torrent
subsystems, policies and stores live in `Gannet.Core`; the WPF shell is the
presentation layer; `Gannet.Host` is the stdio native-messaging bridge used by
the browser connector.

| Project | Target | Role |
| --- | --- | --- |
| `Gannet.Core` | `net8.0` | Engine, models, policies, persistence, protocols, torrent logic |
| `Gannet.Core.Tests` | `net8.0` | Unit and integration tests, loopback servers, crash harness |
| `Gannet.Harness` | `net8.0` | Test servers and child-process crash/resume harness |
| `Gannet.Shell` | `net8.0-windows10.0.19041.0` | WPF desktop application |
| `Gannet.Host` | `net8.0` | Native messaging host for the browser connector |
| `Gannet.Installer` | `net8.0-windows` | Per-user installer |
| `Gannet.Installer.Tests` | `net8.0-windows` | Installer transaction and rollback tests |
| `Gannet.Shell.Tests` | `net8.0-windows10.0.19041.0` | Shell wiring, update and UX tests |

Component flow:

```text
Browser connector  <-- native messaging (stdio) -->  Gannet.Host
                                                         |
                                                   named pipe
                                                         |
                                                    Gannet.Shell
                                                         |
                                        +----------------+----------------+
                                        |                                 |
                                 Gannet.Core engine              aria2 (loopback JSON-RPC)
```

## Repository structure

```text
Gannet/
├── src/                  Windows application, tests and harness
├── extension/            Chromium/Firefox connector source and tests
├── android-app/          Flutter Android app source and tests
├── docs/                 Architecture, install and integration documentation
├── local/                UI language catalogs (en, es, de, fr, ru)
├── packaging/            Installer, runtime provisioning and native launcher
├── scripts/              Developer and soak-test scripts
├── sample-site/          Local HTML fixture
├── tools/                UI verification scripts
├── .github/workflows/    Windows CI and security gates
├── Gannet.sln
├── CHANGELOG.md
├── LICENSE
├── README.md
└── THIRD-PARTY-NOTICES.md
```

## Prerequisites

- Windows 10 build 19041+ or Windows 11, x64
- .NET 8 SDK (8.0.x)
- PowerShell 7 (`pwsh`) for the build and packaging scripts
- Node.js 20 or later for the browser-extension tests
- Optional, for `android-app/`: Flutter 3.41+ and an Android SDK
- Optional, for a full installer build: LLVM `clang` and `lld-link`, the Windows
  10/11 SDK (`rc.exe`, `windows.h`), and the tool binaries listed below

Build-time .NET 8 requirement is separate from the runtime that the installer
bundles.

## Build

```powershell
dotnet restore .\Gannet.sln
dotnet build .\Gannet.sln -c Release --no-restore
```

The desktop executable is written to:

```text
src\Gannet.Shell\bin\Release\net8.0-windows10.0.19041.0\Gannet.Shell.exe
```

The shell loads the bundled UI catalogs from `local\` and the in-app changelog
from `CHANGELOG.md`; both are copied beside the executable by the build.

## Test

Run the full .NET suite sequentially from the repository root:

```powershell
dotnet test .\Gannet.sln -c Release --no-build --no-restore -m:1
```

Run the browser-extension tests:

```powershell
node --test "extension/*.test.mjs"
```

The suite contains unit, integration, loopback-server, installer and shell
tests. A small number of soak and final-soak tests are opt-in and are skipped in
a normal run. Run the full suite before opening a pull request.

The Flutter app has its own tests:

```powershell
cd android-app
flutter pub get
flutter analyze
flutter test
```

## Browser extension installation

### Published Edge connector

The Edge Add-ons listing is documented in
[`extension/README-install.md`](extension/README-install.md). Gannet 1.0.1+
recognises the published Edge origin and registers the native host
automatically.

### Local / unpacked connector

1. Build the native host:

   ```powershell
   dotnet build .\src\Gannet.Host\Gannet.Host.csproj -c Release
   ```

2. Load the extension:
   - Chrome/Edge/Opera/Brave/Vivaldi: open the extensions page, enable
     **Developer mode**, choose **Load unpacked**, and select `extension\`.
   - Firefox: run `pwsh extension\build-firefox.ps1`, then open
     `about:debugging#/runtime/this-firefox` and load `extension-firefox\manifest.json`
     as a temporary add-on.

3. Register the native host for the extension ID shown by the browser:

   ```powershell
   pwsh .\extension\register-host.ps1 -ExtensionId "<id>" -Browsers Chrome,Edge
   ```

See [`extension/README-install.md`](extension/README-install.md) for browser
keys, Firefox IDs and troubleshooting.

## Android app

The Android app is a separate Flutter application:

```powershell
cd android-app
flutter pub get
flutter analyze
flutter test
flutter build apk --debug
```

Its limitations (in-memory history, no background downloads) are documented in
[`android-app/README.md`](android-app/README.md).

## Installer build

The end-user installer is assembled by:

```powershell
pwsh .\packaging\build-installer.ps1
```

The script publishes the shell, host and installer, stages the .NET 8 desktop
runtime, adds the native launchers, and writes `dist\SetupGannet.exe`. It
requires `clang`/`lld-link` and the Windows SDK, and it expects
`publish_out\aria2c.exe`, `publish_out\yt-dlp.exe` and `publish_out\ffmpeg.exe`
to be present. Those binaries are third-party downloads and are not tracked in
this repository; see [`THIRD-PARTY-NOTICES.md`](THIRD-PARTY-NOTICES.md) and
[`docs/INSTALL.md`](docs/INSTALL.md).

## Download and installation

The latest tagged binary release is **v0.5.11**. The current source tree carries
version metadata **1.0.1**; the next release will be published from this source.
Download links use the historical `gannet-downloads` repository name, which
GitHub redirects to this repository.

| File | Purpose |
| --- | --- |
| [`SetupGannet.exe`](https://github.com/Akash-billawa/gannet-downloads/releases/latest/download/SetupGannet.exe) | Full installer (app, host, private .NET 8 Desktop runtime, download tools, browser connector) |
| [`Gannet-Connector-Chrome-v0.5.11.zip`](https://github.com/Akash-billawa/gannet-downloads/releases/latest/download/Gannet-Connector-Chrome-v0.5.11.zip) | Chromium MV3 extension package |
| [`Gannet-Connector-Firefox-v0.5.11.zip`](https://github.com/Akash-billawa/gannet-downloads/releases/latest/download/Gannet-Connector-Firefox-v0.5.11.zip) | Firefox extension package |

Version-pinned files are on the
[v0.5.11 release page](https://github.com/Akash-billawa/gannet-downloads/releases/tag/v0.5.11).
SHA-256 checksums are published in
[`checksums/SHA-256SUMS-v0.5.11.txt`](checksums/SHA-256SUMS-v0.5.11.txt).

Installation is per-user and does not require elevation. The installer keeps
downloads, the journal and settings under `%LOCALAPPDATA%\Gannet` across
reinstalls.

## Privacy

Gannet has no account, no advertising, no analytics and no operator-run
telemetry endpoint. Settings, the queue, the journal and logs stay on the local
machine. See [`PRIVACY.md`](PRIVACY.md).

## Security reporting

Do not open a public issue for a vulnerability. See
[`SECURITY.md`](SECURITY.md).

## Contributing

Bug reports, feature requests and patches are welcome. Read
[`CONTRIBUTING.md`](CONTRIBUTING.md) and
[`CODE_OF_CONDUCT.md`](CODE_OF_CONDUCT.md) first. Security issues follow
[`SECURITY.md`](SECURITY.md).

## License

Gannet Download Manager is free software licensed under the **GNU General
Public License, version 3** (GPL-3.0). See [`LICENSE`](LICENSE).

Third-party components keep their own licenses. See
[`THIRD-PARTY-NOTICES.md`](THIRD-PARTY-NOTICES.md). The Gannet name, icons and
logo identify this project; the license does not grant rights to third-party
components or to the names and marks of their authors.

Copyright (C) 2026 the Gannet authors.

## Current limitations

- The desktop application is Windows-only.
- The projects target .NET 8. Microsoft support for .NET 8 ended on
  10 November 2026; a framework upgrade is tracked separately and is not part of
  this source publication.
- Firefox cannot permanently load the unsigned connector; the temporary add-on
  lasts until Firefox restarts unless the add-on is signed and published.
- A clean source checkout does not contain `aria2c.exe`, `yt-dlp.exe` or
  `ffmpeg.exe`; the installer build expects them in `publish_out\`.
- The Android app stores download history in memory and does not download in the
  background.
- The published binary release (v0.5.11) predates the version in this source
  tree.
- CI runs on Windows only.

## Links

- Repository: https://github.com/Akash-billawa/Gannet
- Releases: https://github.com/Akash-billawa/gannet-downloads/releases
- Issues: https://github.com/Akash-billawa/Gannet/issues
