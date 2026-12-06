# Gannet connector — install

Clean-room minimal MV3 extension with three jobs: automatic takeover of
capturable link/browser downloads, a "Download with Gannet" context-menu entry,
and a floating media panel on pages with video or audio. It never downloads
anything itself - it forwards candidates (plus the browser's cookies,
User-Agent and page Referer for the exact URL) to the Gannet native messaging
host, which hands them to the running Gannet shell.

## Published Edge connector (recommended)

For normal Microsoft Edge use, install **Gannet Connector** directly from the
Microsoft Edge Add-ons listing:

* Listing URL: `https://microsoftedge.microsoft.com/addons/detail/lipeffkghnaemgfdccaemgnkngoimglj`
* Store listing ID: `0RDCKF9Q5Q5K` (this is a store listing identifier, **not** an
  extension ID, and must never be added to an allow-list)
* Built-in CRX / extension ID: `lipeffkghnaemgfdccaemgnkngoimglj`
  (`chrome-extension://lipeffkghnaemgfdccaemgnkngoimglj/`)

Gannet 1.0.1+ detects Edge, includes the published Edge origin in the built-in
Chromium allow-list, and registers `com.gannet.host` automatically — no
`extension-ids.json` is needed. Use **Options → Browser Integration → Register /
Repair** if you ever need to rewrite the manifest or re-register Edge.

## Local development (unpacked / unpublished builds)

The store path above is the normal user path for Microsoft Edge. The table and
instructions below are for local development, unpacked builds, or browsers
without a published store listing:

| Browser | Engine | Install | Native host key |
| --- | --- | --- | --- |
| Chrome | Chromium | `chrome://extensions` → Developer mode → Load unpacked | `HKCU\Software\Google\Chrome\NativeMessagingHosts` |
| Edge | Chromium | `edge://extensions` → Developer mode → Load unpacked | `HKCU\Software\Microsoft\Edge\NativeMessagingHosts` |
| Opera | Chromium | `opera://extensions` → Developer mode → Load unpacked | `HKCU\Software\Opera Software\NativeMessagingHosts` |
| Firefox | Gecko | `about:debugging#/runtime/this-firefox` → Load Temporary Add-on | `HKCU\Software\Mozilla\NativeMessagingHosts` |
| IE (legacy) | Trident | not possible (no extension API) | — |

The Options dialog's **Browser Integration** list writes the same keys as
"Register / Repair" and this script; use whichever is convenient. IE has no
row toggle because no extension can run there - the clipboard monitor, Tasks →
Add URL, and the `/d` command line are its capture paths.

## 1. Build the host

The native host is `src\Gannet.Host` — a tiny stdio wrapper speaking the
native-messaging spec (4-byte little-endian length-prefixed JSON on
stdin/stdout). Capture messages use a versioned envelope with a 256 KiB frame
limit; the host forwards them over the current-user-only `Gannet.Capture.<UserSID>`
named pipe, waits for the shell's correlated acknowledgement, and then acks
`{ok, count, error}` back to the browser. Media batches also carry the page URL
as the Referer.

    dotnet build C:\Gannet\src\Gannet.Host\Gannet.Host.csproj

For local testing you can skip the browser entirely and send a capture
request with the harness:

    Gannet.Harness.exe --nm-send "https://example.com/file.zip"

The running Gannet shell opens its File Info dialog with the URL prefilled —
the same path a browser capture will take.

If the target machine has no .NET 8 runtime on PATH, publish self-contained
instead (`dotnet publish src\Gannet.Host -c Release -r win-x64
--self-contained -p:PublishSingleFile=true`) and pass the published exe to
the registration script's `-HostExe`.

## 2. Load the extension

Chromium (Chrome, Edge, Opera):

1. Extensions page (`chrome://extensions`, `edge://extensions`,
   `opera://extensions`) -> enable developer mode.
2. "Load unpacked" -> select this `extension/` folder.
3. Copy the extension ID shown on the card.

Firefox needs its own build because the manifest carries a stable add-on id:

1. `pwsh extension\build-firefox.ps1` (writes `extension-firefox/` plus
   sideload zips under `dist/`).
2. `about:debugging#/runtime/this-firefox` -> **Load Temporary Add-on...** ->
   pick `extension-firefox/manifest.json`.
3. The add-on id is `gannet-connector@example.com`; a temporary load survives
   until Firefox restarts. Permanent unsigned installs are not possible, so a
   store listing (and signing) is the only way past that - out of scope here.

## 3. Register the host manifests

The Gannet app and installer automatically write the native-messaging manifest
and the `HKCU\Software\Microsoft\Edge\NativeMessagingHosts\com.gannet.host`
registry key (along with keys for other installed Chromium browsers). You only
need `register-host.ps1` for a dev/unpacked build or a browser the app did not
detect.

`register-host.ps1` generates the real manifests (built exe path + your
extension ids) into `%LOCALAPPDATA%\Gannet` — the same directory the shell writes —
and writes the per-user (HKCU, no admin) registry key for the browsers you
choose:

    pwsh extension\register-host.ps1 -ExtensionId "your28charExtensionId"
    pwsh extension\register-host.ps1 -ExtensionId "..." -Browsers Chrome,Edge,Opera
    pwsh extension\register-host.ps1 -Browsers Firefox

Two files are used because the browsers validate different allow-lists:

* `com.gannet.host.json` — `allowed_origins` (`chrome-extension://<id>/`), read by
  Chrome, Edge, Opera and Chromium forks.
* `com.gannet.host.firefox.json` — `allowed_extensions` (`<addon id>`), read by
  Firefox only.

It auto-detects `src\Gannet.Host\bin\{Release,Debug}\net8.0\Gannet.Host.exe`
(or take `-HostExe`), and accepts comma-separated values (also works via
`pwsh -File`, which does not split arrays). `extension\com.gannet.host.json`
stays as the placeholder template; the live copies are the generated ones.
Re-run the script any time an id or binary location changes. The Options dialog
writes the same two manifests when you press Save.

## 4. Use

Left-click a link whose path ends in a capturable type (archives, installers,
documents, audio/video, subtitle files) or that carries a `download`
attribute; the extension hands it to Gannet instead of letting the browser
download it. Hold **Ctrl** (or Cmd) to force capture of any http(s) link, or
**Alt**/**Shift** to leave the click to the browser. Browser-native downloads
that still start (Content-Disposition, a missed click) are intercepted through
`downloads.onCreated`; the browser copy is cancelled only after Gannet acks the
handoff, and a 15 s fallback window keeps redirects from re-capturing it.

Right-click any link -> "Download with Gannet" also opens the URL in the
shell's File Info dialog.

Google Drive's virus-scan warning page is handled explicitly. A large shared
file shows an interstitial whose **Download anyway** control submits a form to
`drive.google.com/uc`, `docs.google.com/uc`, or
`drive.usercontent.google.com/download`. The content script intercepts that
click (and the form's `submit` event, for Enter or `requestSubmit`), copies
every form field, forces `export=download&confirm=t`, and hands the resulting
`https://drive.usercontent.google.com/download?...` URL to Gannet with the page
as Referer and the `.uc-name-size` filename. If Gannet is unavailable, the
original form submits unchanged so the browser download still happens, and the
resulting `downloads.onCreated` item is left alone. A Drive download that
starts anyway is still captured through `downloads.onCreated`: the worker
briefly settles an extensionless `application/octet-stream` item so Chrome can
fill in the filename/MIME, treats Drive's `/uc` and `/download` endpoints as
files after the usual site/address exclusions, and lets the shell recover the
real name from `Content-Disposition` when the browser supplied only a generic
`download` placeholder.

On a page with media, a compact glass **Download** pill appears at the video's
top-left corner with the best available quality beside it. Click the pill to
open a 360 px stream popover: the page title is shown in the header, and each
numbered row carries the stream's own title plus a details line such as
`MP4 file · quality 1080p HD` or `TTML file · English subtitles`, alongside its
mux type (Video + Audio, Audio Only, Subtitle, and so on). Click a row to queue
that stream, or **Download all** to queue the best video plus its audio track,
every subtitle track, and any other listed file.
The pill stays clear of the player's native bottom controls and dims to 40%
while the pointer is idle or resting on those controls. Drag the pill or the
popover header to move the panel anywhere on screen; a dragged panel keeps its
viewport position while the page scrolls, and double-clicking its surface
restores the anchored position. The **?** button beside **×** opens a short help
dialog covering capture, streams, dragging, and dismissal. The batch is queued
straight into the shell (no dialog) with the page URL as Referer, so hot-link
protected hosts accept it. Order Online and queue actions apply as usual.

Captures read cookies with `chrome.cookies.getAll({url})` and forward them
with the page UA/Referer; Gannet scopes those cookies to the captured URL and
passes them to the HTTP engine and to yt-dlp (temporary Netscape file, deleted
after the run). Cookies are cached for 30 s per exact URL, capped at 64
cookies / 64 KiB, and are persisted with the download job so resumes keep
working after a shell restart.

**MV3 limitation:** Chrome/Edge no longer allow blocking `webRequest` response
takeover, so Gannet cannot sniff the final `Content-Type` before the browser
starts a download. Automatic capture therefore keys off the URL extension,
`download` attributes, and `downloads.onCreated`; the worker gives an
extensionless `application/octet-stream` download a short settle window so a
`Content-Disposition` filename can decide, and Drive's `/uc` / `/download`
endpoints are recognized even when the response has no filename. Other
extensionless attachments still reach the context menu / media panel but may
not be taken over automatically.

Scope: progressive http(s) media plus HLS and DASH. The worker taps network
requests for `.m3u8`/`.mpd` manifests, so streams that only exist as MSE
`blob:` URLs still appear in the panel after the first segment request
(`hls`/`dash` badge). HLS downloads work for unencrypted and AES-128 content;
SAMPLE-AES / Widevine / PlayReady rows are refused as DRM. DASH manifests are
parsed in the page and expanded into one row per clear video quality (the
highest is checked; the best clear audio track is selected automatically).
The shell downloads both tracks and remuxes them into a playable MP4. DRM
representations are refused. `blob:` and `data:` URLs are still skipped by the
DOM pass. Detection runs in the top frame, so media inside cross-origin
Iframes is not offered. Reload the unpacked extension after updating (current
version 0.5.9). If an already-open profile keeps the previous behavior, fully
quit the browser — including its background processes — and reopen it: an open
Chromium profile can keep the old service worker script cache even after a
Reload, and only a full exit registers the new worker. Connector 0.5.4 labels
captures so Gannet can ignore historical download replays; until the new worker
loads, Gannet's own burst gate suppresses the replay. Connector 0.5.5 sizes DASH
rows from the manifest duration (not the page `<video>`, which may be playing
an ad). Connector 0.5.6 asks Gannet to measure the real segment sizes when the
media menu opens, so a row shows `≈ 513.5 MB` — the file that will actually be
written — instead of the old `up to 1.2 GB` peak-bandwidth bound. A row shows
`size measuring...` until the probe returns; if the CDN refuses, the size is
left out and the queue still measures exactly when the download starts.
Connector 0.5.7 takes over Drive's virus-scan warning form, settles opaque
browser downloads for `Content-Disposition`, and names a Drive capture from
the warning page or the server response instead of a generic `download`.
Connector 0.5.9 loads `special-keys.js` before `takeover.js`; Options > General
> Keys chooses the modifiers that force a download or let the browser manage
the click (defaults Ctrl and Alt).

## Canonical Chromium extension ID

By default, `com.gannet.host.json` allows both the deterministic dev Chrome/Edge
extension ID `haeddpbbkachpmpefgcpcpifedljcicm` (derived from the key in
`manifest.json`: SHA-256 of the DER public key, first 16 bytes, hex nibbles
mapped to a–p) and the published Microsoft Edge extension ID
`lipeffkghnaemgfdccaemgnkngoimglj`
(`chrome-extension://lipeffkghnaemgfdccaemgnkngoimglj/`). Additional private or
development extension IDs can be merged via
`%LOCALAPPDATA%\Gannet\extension-ids.json` (invalid entries, wildcards,
placeholders, and Store listing IDs such as `0RDCKF9Q5Q5K` are ignored or
rejected).
