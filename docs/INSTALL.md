# Install Gannet

## Requirements

- Windows 10 or 11, x64
- No administrator rights required — the installer writes under your user profile

## Install

1. Download `SetupGannet.exe` from the
   [latest release](https://github.com/Akash-billawa/gannet-downloads/releases/latest).
2. Verify the SHA-256 checksum (see below).
3. Run the installer and choose **Install**. It deploys the app, native host,
   one private .NET 8 Desktop runtime and the browser connector files.
4. In the Setup window choose **Browser connector** to complete the one-time
   browser confirmation for your browser.

The installer keeps your downloads, journal and settings under
`%LOCALAPPDATA%\Gannet` across reinstalls.

## Verify the download

```powershell
Get-FileHash .\SetupGannet.exe -Algorithm SHA256
```

Expected value for v0.5.11:

```
4b7c9dc1050779b830dd1df5e3df0a342e00d6f4543b771ea6dfe381930b45d7
```

If it differs, do not run the installer.

## Browser connector

The connector is an MV3 extension. When published in the Chrome Web Store, Edge
Add-ons and Firefox AMO, the Setup window offers a one-click store button. Until
then, the bundled connector folder can be loaded once through the browser's
developer-mode flow; the Setup dialog opens the right page and folder for you.

For store reviewers, see [`EDGE-REVIEW-NOTES.md`](EDGE-REVIEW-NOTES.md), which
also explains how to register a not-yet-published extension ID with the native
host.

## Uninstall

Start Menu > Gannet > Uninstall Gannet, or Windows Settings > Apps > Gannet.
User data under `%LOCALAPPDATA%\Gannet` is kept for a future reinstall; delete
that folder manually if you want it removed.

## Third-party components

The installer bundles these locally executed tools, each under its own license:

- **FFmpeg** — media processing (LGPL/GPL build as shipped)
- **yt-dlp** — media URL resolution (Unlicense)
- **aria2c** — download engine (GPL-2.0-or-later)

They are launched by Gannet on your machine. Their network activity is limited
to URLs you ask Gannet to fetch.
