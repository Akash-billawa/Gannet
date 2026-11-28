# Gannet

**Dives fast. Brings it back.**

Gannet is a Windows desktop download manager with automatic browser download
takeover, page media (video/music) capture, and an authenticated handoff to the
desktop app. The browser connector is a small MV3 extension that talks to a
per-user native messaging host — no account, no admin rights, no background
service.

- **Latest version:** 0.5.11
- **Platform:** Windows 10/11 x64
- **Installation:** per-user, no administrator rights required

## Download

| File | Purpose |
|---|---|
| [`SetupGannet.exe`](https://github.com/Akash-billawa/gannet-downloads/releases/latest/download/SetupGannet.exe) | Full installer (app, host, private .NET 8 Desktop runtime, download tools, browser connector) |
| [`Gannet Connector for Chrome/Edge`](https://github.com/Akash-billawa/gannet-downloads/releases/latest/download/Gannet-Connector-Chrome-v0.5.11.zip) | Chromium MV3 extension package |
| [`Gannet Connector for Firefox`](https://github.com/Akash-billawa/gannet-downloads/releases/latest/download/Gannet-Connector-Firefox-v0.5.11.zip) | Firefox MV3 extension package |

Version-pinned links are available on the
[v0.5.11 release page](https://github.com/Akash-billawa/gannet-downloads/releases/tag/v0.5.11).
SHA-256 checksums are published in
[`checksums/SHA-256SUMS-v0.5.11.txt`](checksums/SHA-256SUMS-v0.5.11.txt).

## Install

1. Download `SetupGannet.exe` and run it.
2. The installer puts the app, native host, runtime and connector files in your
   user profile; it does not require elevation.
3. Open Gannet and use **Browser connector** in the Setup window for the
   one-time browser confirmation. Store listings, when published, turn this
   into a single **Add to browser** click.

See [`docs/INSTALL.md`](docs/INSTALL.md) for details and
[`docs/EDGE-REVIEW-NOTES.md`](docs/EDGE-REVIEW-NOTES.md) for the native-messaging
test path used by store reviewers.

## Verify a download

```powershell
Get-FileHash .\SetupGannet.exe -Algorithm SHA256
```

Compare the result with the published checksum. Do not install a binary whose
hash does not match.

## Privacy

Gannet does not require an account and does not send telemetry to us. Settings,
the download queue and journal are kept locally under `%LOCALAPPDATA%\Gannet`.
Details: [`PRIVACY.md`](PRIVACY.md).

## Support

Questions, bug reports and feature requests: [`SUPPORT.md`](SUPPORT.md).

## License

The binaries and documentation in this repository are proprietary. See
[`LICENSE`](LICENSE). Bundled third-party tools keep their own licenses; see
[`docs/INSTALL.md`](docs/INSTALL.md#third-party-components).
