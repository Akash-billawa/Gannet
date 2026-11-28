# Gannet 0.5.11

This release publishes the full per-user Windows installer and the three
store-upload packages for the Gannet browser connector.

## Highlights

- Full installer: app, native messaging host, one private .NET 8 Desktop runtime
  and the bundled download tools. Runs per-user, no administrator rights.
- Browser connector bundled into `connector/chromium` and `connector/firefox`
  with a guided **Browser connector** Setup panel.
- Connector description shortened to meet store limits; store packages exclude
  development-only files and the development-only manifest ID fields.
- Reinstall preserves user data under `%LOCALAPPDATA%\Gannet`.

## Assets

| Asset | SHA-256 |
|---|---|
| `SetupGannet.exe` | `4b7c9dc1050779b830dd1df5e3df0a342e00d6f4543b771ea6dfe381930b45d7` |
| `Gannet-Connector-Chrome-v0.5.11.zip` | `a839c5ff65394cd71dd3272d18526bc446d58e9765f7b262d20debf09cda2278` |
| `Gannet-Connector-Edge-v0.5.11.zip` | `a839c5ff65394cd71dd3272d18526bc446d58e9765f7b262d20debf09cda2278` |
| `Gannet-Connector-Firefox-v0.5.11.zip` | `063cfd7b283001c2a68fcdfc2fae8eeeea9f7710662e73fb029e5f6678a3f876` |

Also attached: `SHA-256SUMS-v0.5.11.txt`.

## Notes for store reviewers

The extension needs the desktop app installed to exercise native messaging.
Full instructions are in [`docs/EDGE-REVIEW-NOTES.md`](docs/EDGE-REVIEW-NOTES.md)
in this repository.

## Known limitations

- One-click store installation becomes available after the extension listings
  are approved and their URLs are configured in the app.
- If the extension ID is not yet known, a reviewer can register it locally with
  `%LOCALAPPDATA%\Gannet\extension-ids.json`; no reinstall is needed.
