# Reviewer notes — Gannet Connector (Edge Add-ons)

Gannet is a Windows download manager with a browser connector. The extension
uses Chrome-style native messaging (`nativeMessaging`) to hand captured
downloads and page-media requests to a local host executable. To test the full
path, a reviewer needs the desktop app installed as well as the extension.

## Test setup

1. Download and run the desktop app:
   `https://github.com/Akash-billawa/gannet-downloads/releases/latest/download/SetupGannet.exe`
   (SHA-256 is published in
   [`checksums/SHA-256SUMS-v0.5.11.txt`](../checksums/SHA-256SUMS-v0.5.11.txt)).
   Installation is per-user and needs no administrator rights.
2. Install the Gannet Connector extension from this store listing.
3. Open `edge://extensions`, enable **Developer mode**, and copy the extension
   ID shown on the card.
4. Create the file `%LOCALAPPDATA%\Gannet\extension-ids.json` with:

   ```json
   {
     "allowed_origins": [
       "chrome-extension://<EDGE-EXTENSION-ID>/"
     ]
   }
   ```

   Replace `<EDGE-EXTENSION-ID>` with the ID copied in step 3. This tells the
   local native messaging host to accept the published store extension; the
   default manifest only permits the unpacked development ID.
5. Restart Gannet (or use its Browser Integration > **Repair** action), then
   reload the extension.
6. Start a download in the browser, or use the connector's media panel. The
   capture should appear in the Gannet download list.

## Expected result

The extension connects to `com.gannet.host` and the download is handed to the
running Gannet app. No account, sign-in or remote service is involved.

## Permission justification

| Permission | Why |
|---|---|
| `activeTab`, `scripting` | Read the current page and inject the capture bridge when the user starts a download |
| `downloads` | Intercept and hand off browser downloads |
| `nativeMessaging` | Talk to the locally installed Gannet host over stdio |
| `contextMenus` | Offer "Download with Gannet" on links |
| `storage` | Keep local connector preferences |
| `webRequest` | Observe media manifest responses on the current page |
| `http://*/*`, `https://*/*` | Required because downloads and media can occur on any site the user visits |
| optional `cookies`, `tabs` | Only for authenticated handoff when the user enables it |

## Privacy

Gannet operates no analytics, advertising or telemetry service. See
[`PRIVACY.md`](../PRIVACY.md).
