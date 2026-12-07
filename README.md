<p align="center">

<picture><source media="(prefers-color-scheme: dark)" srcset="src/Gannet.Shell/gannet-logo.png"><img alt="Gannet logo" src="src/Gannet.Shell/gannet-logo-light.png" width="140"></picture>

# Gannet Download Manager

**Dives fast. Brings it back.**

Gannet is a Windows download manager with browser integration, media downloading and BitTorrent support.

[![Download](https://img.shields.io/badge/Download_latest_release-5A6068?style=for-the-badge)](https://github.com/Akash-billawa/Gannet/releases/latest)

[![Windows build and test](https://github.com/Akash-billawa/Gannet/actions/workflows/ci-security-i18n.yml/badge.svg)](https://github.com/Akash-billawa/Gannet/actions/workflows/ci-security-i18n.yml)
![Release](https://img.shields.io/github/v/release/Akash-billawa/Gannet)
![License](https://img.shields.io/badge/license-GPL--3.0-blue)
![Platform](https://img.shields.io/badge/platform-Windows_10%2F11-lightgrey)

</p>

## Screenshots

<picture>
  <source media="(prefers-color-scheme: dark)" srcset="docs/assets/screenshots/main-dark.png">
  <img alt="Gannet main window with a large ISO downloading alongside paused, queued, and completed sample downloads" src="docs/assets/screenshots/main-light.png">
</picture>

<sub>Sample downloads shown. Host names use the reserved <code>.example</code> domain; no personal files or paths are depicted.</sub>

| Configuration | Site Grabber |
| --- | --- |
| <img alt="Gannet Configuration dialog with language, startup, tray and clipboard options" src="docs/assets/screenshots/configuration-dark.png" width="440"> | <img alt="Gannet Site Grabber wizard on step 1, with start page, project name and template fields" src="docs/assets/screenshots/site-grabber-dark.png" width="440"> |
| Settings stay grouped by section, in the same dark theme as the main window. | A four-step wizard walks from the start page to the list of saved files. |

## Key benefits

- **Per-user and private:** runs per user, needs no administrator rights, has no account and sends no telemetry.
- **Resilient HTTP/HTTPS downloads:** segmented transfers with resume, HTTP/2 preference, mirrors, rate limits, hourly quotas and a crash-safe JSON journal.
- **Media and BitTorrent support:** DASH/HLS manifest downloading and muxing, optional `yt-dlp` integration, and BitTorrent through a bundled aria2 engine.
- **Browser integration:** Chromium MV3 and Firefox connectors with automatic download takeover, a page media panel and cookie/header handoff.
- **Safe defaults:** DPAPI-protected secrets at rest, loopback-only engine RPC with a per-session secret, redirect and path guards, and Mark-of-the-Web handling.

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

## Download and installation

The latest published release is **v1.0.6**, built from the current source tree.
Downloads are published as releases on this repository.

| File | Purpose |
| --- | --- |
| [`SetupGannet.exe`](https://github.com/Akash-billawa/Gannet/releases/latest/download/SetupGannet.exe) | Full installer (app, host, private .NET 10 Desktop runtime, download tools, browser connector) |
| [`Gannet-Connector-Chrome-v1.0.6.zip`](https://github.com/Akash-billawa/Gannet/releases/latest/download/Gannet-Connector-Chrome-v1.0.6.zip) | Chromium MV3 extension package |
| [`Gannet-Connector-Firefox-v1.0.6.zip`](https://github.com/Akash-billawa/Gannet/releases/latest/download/Gannet-Connector-Firefox-v1.0.6.zip) | Firefox extension package |

Version-pinned files are on the
[v1.0.6 release page](https://github.com/Akash-billawa/Gannet/releases/tag/v1.0.6).
SHA-256 checksums are published in
[`SHA256SUMS-v1.0.6.txt`](https://github.com/Akash-billawa/Gannet/releases/download/v1.0.6/SHA256SUMS-v1.0.6.txt).

Installation is per-user and does not require elevation. The installer keeps
downloads, the journal and settings under `%LOCALAPPDATA%\Gannet` across
reinstalls.

### Supported platforms

| Surface | Support |
| --- | --- |
| Gannet desktop app | Windows 10 build 19041+ / Windows 11, x64 |
| Browser connector | Chrome, Edge, Opera, Brave, Vivaldi (Chromium MV3); Firefox 128+ |
| Android app | Android 10 (API 29)+ — separate Flutter app in `android-app/` |

The desktop app is Windows-only. The `Gannet.Core` library targets `net10.0`, but
the shell, installer and browser host are Windows components.

### Silent installation (WinGet)

SetupGannet.exe supports unattended installation for WinGet and scripts.
No confirmation or button clicks are required in either automated mode.
The process exits 0 on success and 1 on failure.

| WinGet mode | Switch | Behaviour |
| --- | --- | --- |
| Silent | --silent | No installer UI is displayed. |
| SilentWithProgress | --silent-with-progress | A small, non-interactive progress window shows the current installation stage (extracting files, checking the .NET runtime, installing Gannet, completing installation). It closes automatically when installation finishes or fails. |

The /silent-with-progress spelling is also accepted. In a WinGet manifest
(installerType: exe) configure:

    Switches:
      Silent: --silent
      SilentWithProgress: --silent-with-progress

Installation remains per-user (no elevation) and uses the same install paths,
logging and rollback behaviour as interactive installation.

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

## Privacy and security

Gannet has no account, no advertising, no analytics and no operator-run
telemetry endpoint. Settings, the queue, the journal and logs stay on the local
machine. See [`PRIVACY.md`](PRIVACY.md).

Do not open a public issue for a vulnerability. See
[`SECURITY.md`](SECURITY.md).

## Architecture overview

Gannet is one long-lived desktop application. The download engine, torrent
subsystems, policies and stores live in `Gannet.Core`; the WPF shell is the
presentation layer; `Gannet.Host` is the stdio native-messaging bridge used by
the browser connector.

| Project | Target | Role |
| --- | --- | --- |
| `Gannet.Core` | `net10.0` | Engine, models, policies, persistence, protocols, torrent logic |
| `Gannet.Core.Tests` | `net10.0` | Unit and integration tests, loopback servers, crash harness |
| `Gannet.Harness` | `net10.0` | Test servers and child-process crash/resume harness |
| `Gannet.Shell` | `net10.0-windows10.0.19041.0` | WPF desktop application |
| `Gannet.Host` | `net10.0` | Native messaging host for the browser connector |
| `Gannet.Installer` | `net10.0-windows` | Per-user installer |
| `Gannet.Installer.Tests` | `net10.0-windows` | Installer transaction and rollback tests |
| `Gannet.Shell.Tests` | `net10.0-windows10.0.19041.0` | Shell wiring, update and UX tests |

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

See [`docs/ARCHITECTURE.md`](docs/ARCHITECTURE.md) for the full architecture guide and diagram.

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

## Build and develop

Prerequisites, build commands, test execution, and installer packaging
instructions are in the [Developer guide](docs/DEVELOPING.md).

For end-user installation and SHA-256 verification steps, see
[docs/INSTALL.md](docs/INSTALL.md).

## Support

- Bug reports and feature requests: [GitHub Issues](https://github.com/Akash-billawa/Gannet/issues)
- Security vulnerability reports: [`SECURITY.md`](SECURITY.md)
- Privacy questions: [`PRIVACY.md`](PRIVACY.md)

## Contributing

Bug reports, feature requests and patches are welcome. Read
[`CONTRIBUTING.md`](CONTRIBUTING.md) and
[`CODE_OF_CONDUCT.md`](CODE_OF_CONDUCT.md) first. Security issues follow
[`SECURITY.md`](SECURITY.md).

## Support Gannet

Gannet is free and open source, with no ads and no telemetry. If it saves you time, you can support its development by buying me a coffee.

<a href="https://buymeacoffee.com/akash_billawa"><img src="https://img.buymeacoffee.com/button-api/?text=Buy me a coffee&emoji=☕&slug=akash_billawa&button_colour=FFDD00&font_colour=000000&font_family=Poppins&outline_colour=000000&coffee_colour=ffffff" alt="Buy Me a Coffee" /></a>

## License

Gannet Download Manager is free software licensed under the **GNU General
Public License, version 3** (GPL-3.0). See [`LICENSE`](LICENSE).

Third-party components keep their own licenses. See
[`THIRD-PARTY-NOTICES.md`](THIRD-PARTY-NOTICES.md). The Gannet name, icons and
logo identify this project; the license does not grant rights to third-party
components or to the names and marks of their authors.

Copyright (C) 2026 the Gannet authors.

## Code signing

**Status: not yet active.** Gannet is in the process of applying for free code
signing through SignPath. No Gannet binary is currently signed through
SignPath; signing will only be used after SignPath approval and integration
are complete, and this section will be updated at that time.

Free code signing provided by SignPath.io, certificate by SignPath Foundation.

### Responsibilities

- **Project author** — the maintainer of Gannet, currently Akash-billawa
  (repository owner). The author develops the software, prepares releases,
  and submits release artifacts for signing.
- **Reviewer** — reviews proposed changes and verifies that a release
  artifact corresponds to the reviewed source code in this repository before
  it is submitted for signing. Gannet currently has a single maintainer, so
  the author also acts as reviewer.
- **Approver** — explicitly approves each signing request in the SignPath
  service. No certificate is issued unless a signing request has been
  approved; approving a request confirms that the artifact is the intended
  Gannet release binary built from this repository. The maintainer holds the
  approver role in SignPath.

### Privacy

How Gannet handles data is described in the [Privacy Policy](PRIVACY.md).

### Binaries covered by signing

Once signing is active, only the Windows release binaries produced by
packaging/build-installer.ps1 from this repository will be signed:

- SetupGannet.exe — the per-user installer/bootstrapper
- app\Gannet.Shell.exe and app\Gannet.CrashReporter.exe
- host\Gannet.Host.exe
- installer\Gannet.Installer.exe

Browser connector packages are distributed and signed separately through the
browser stores and are not covered by this policy.

## Current limitations

- The desktop application is Windows-only.
- The projects target .NET 10 (LTS, supported to November 2028). The
  installer bundles a private .NET 10.0.15 Desktop runtime, so no separate
  runtime install is required.
- Firefox cannot permanently load the unsigned connector; the temporary add-on
  lasts until Firefox restarts unless the add-on is signed and published.
- A clean source checkout does not contain `aria2c.exe`, `yt-dlp.exe` or
  `ffmpeg.exe`; the installer build expects them in `publish_out\`.
- The Android app stores download history in memory and does not download in the
  background.
- CI runs on Windows only.

## Links

- Repository: https://github.com/Akash-billawa/Gannet
- Releases: https://github.com/Akash-billawa/Gannet/releases
- Issues: https://github.com/Akash-billawa/Gannet/issues
