# Privacy policy — Gannet

**Effective:** 2026-11-28 · **Release:** v0.5.11 (latest published); source version 1.0.4 (unreleased)

This policy describes what the Gannet desktop app and its browser connector do
with data. It applies to the installer published at
`github.com/Akash-billawa/Gannet` and to the Gannet Connector extension.

## Short version

Gannet runs locally. There is no account and no telemetry channel back to us.
Your download queue, journal and settings live on your machine in
`%LOCALAPPDATA%\Gannet`.

## Data stored locally

- Settings, the download queue, piece-priority state and the recovery journal,
  under `%LOCALAPPDATA%\Gannet`.
- The native messaging host manifest, which contains the path to the local host
  executable and the allowed browser extension IDs.
- Optional store-ID overrides in `%LOCALAPPDATA%\Gannet\extension-ids.json`.

This data is not uploaded by Gannet.

## Network access

- During installation, Gannet may download pinned, hash-verified components
  (for example the .NET Desktop runtime when it is not already installed).
- When you ask Gannet to download a URL, it connects to that URL and to the
  hosts required to resolve it (including peer-to-peer swarms for torrents).
- The browser connector passes capture requests to the local native messaging
  host over a standard-input/standard-output pipe. It does not forward them to
  a Gannet-operated server.

We do not operate analytics, advertising or crash-reporting endpoints in the
desktop app or extension.

## Updates

- Update checks fetch the signed manifest `stable.json` from the GitHub Releases `latest/download` path only when you press **Check now** (or on the opted-in schedule). No account, device ID, telemetry or download history is sent; only a standard HTTPS GET.
- Before anything is installed the manifest Ed25519 signature, exact file size and SHA-256 must pass. This build is not Authenticode-signed, so the Updates page shows "Windows publisher signature: none" - the signed manifest is the trust anchor.
- Downloaded installers are staged under the Gannet data folder `update-staging` and deleted after failed verification.

## Permissions requested by the browser extension

`activeTab`, `contextMenus`, `downloads`, `nativeMessaging`, `scripting`,
`storage` and `webRequest`, plus host access to `http://*/*` and `https://*/*`.
These are needed to observe the page you are on, intercept downloads you start,
and hand them to the local Gannet host. Optional `cookies` and `tabs` access is
requested only when needed for authenticated handoff. No permission is used to
build a browsing profile on our systems.

## Third-party components

The installer bundles FFmpeg, yt-dlp and aria2c. They run locally and have their
own licenses and privacy practices. Downloading from a site is governed by that
site's terms and privacy policy.

## Your choices

You can uninstall Gannet at any time via Windows Settings > Apps > Gannet or the
Start Menu shortcut. Uninstalling removes the installed application folder and
browser registration; user data under `%LOCALAPPDATA%\Gannet` is retained so a
later reinstall can restore your queue and settings. Remove that folder
manually if you want local data deleted as well.

Gannet contains links (for example the Buy Me a Coffee link in About). Links open only in your web browser when you click them; Gannet itself sends nothing to those sites. Buy Me a Coffee's own privacy policy applies once you are on its site.

## Contact

Questions about this policy: **poojaryakash55@gmail.com**.
