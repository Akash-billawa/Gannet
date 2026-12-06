> **Update 2026-12-05 — published Edge connector:** Gannet Connector is published in Microsoft Edge Add-ons (listing `0RDCKF9Q5Q5K`; CRX id `lipeffkghnaemgfdccaemgnkngoimglj`). Gannet 1.0.1+ includes `chrome-extension://lipeffkghnaemgfdccaemgnkngoimglj/` in the built-in allow-list, registers the Edge native-messaging key automatically, and needs no `extension-ids.json`. Browser Integration > Register / Repair re-audits the manifest and re-registers Edge. The historical evidence below was gathered with the unpacked development id `haeddpbbkachpmpefgcpcpifedljcicm`; it remains valid for that setup.

# 15 — FF-0013: browser download interception (Edge) — addendum

## The sandbox failure the owner hit (fallback-pass on attachment.pdf)

**This is the exact evidence chain, not a hypothesis list.**

1. The manual-testing portable package shipped a **framework-dependent host**:
   `Gannet.Host.deps.json` (1 620 bytes) + `runtimeconfig.json` declaring
   `"framework": "Microsoft.NETCore.App"` 8.0.0 and a `Gannet.Host.dll` built
   against it — with none of the ~190 framework files bundled (`mscorlib`,
   `System.Private.CoreLib`, `mscordaccore`, etc. were all absent). Its only
   managed runtime carried by the folder were the shell's own `coreclr.dll`,
   `hostfxr.dll`, `hostpolicy.dll` — none of which satisfy a declared
   `framework` requirement that no system runtime can fulfill.

2. A bare Windows Sandbox has **no system .NET 8 runtime**. When Edge spawned
   `Gannet.Host.exe` (path correct, manifest correct, extension id correct — all
   verified), `hostfxr` found no shared framework and the host process exited
   before reading a single message. The extension's `sendNativeMessage(...)`
   therefore rejected for every message type, including `gannet-config`.

3. The takeover handoff chain degrades exactly as the code allows:
   `gannet-takeover` -> `getCaptureRules()` errors are swallowed (defaults
   used, pdf still allowed) -> `sendCapture` calls the same broken host ->
   reply `{ok:false, error:"native messaging unavailable"}` -> not `ignored`
   -> `fallback()` marks `fallbackUntil[url]` and navigates.

4. Edge now performs the browser download. `downloads.onCreated` fires,
   `isCapturableUrl` finds `pdf` in the type list (fresh, in_progress, pdf) —
   but the URL carries the fallback marker from step 3, so the decision is
   `fallback-pass / fallback-marked-url` and the browser copy is left alone.
   The inspection printed `attachment: false` because the sandbox fixture
   serves `.pdf` **inline** (Content-Type application/pdf, no
   Content-Disposition) — there is no attachment to note.

**Fix (source-verified): the package now ships the self-contained host
(publish `--self-contained true`, ~190 files, `includedFrameworks 8.0.33`),
the same proven layout the installed app uses. Launched headlessly against
live native-messaging framing, the package's host answers `gannet-config` with
the full settings payload — proof it starts on a machine with no system
.NET 8.**

**Diagnostics fix (takeover.js 0.5.11):** the handoff failure now logs
`[Gannet] takeover handoff failed, falling back` with a redacted host
(origin + path only) and the exact reason — so a broken host can never again
look like indistinguishable "fallback-pass" with no cause.

**Regression tests (takeover.test.mjs, VM harness):**
host-ok -> no marker; host-fail -> marker + navigation; ignored -> navigate
without marker; throw -> navigation without marker. All pass on the actual
`takeover.js` that ships.

What the owner saw in the Service Worker console was the media classifier
finding the PDF link as a capturable media candidate — not a download
decision, and not proof of a handoff. It fires with or without any native
host.

## Unresolved-after-this-fix

- An Edge profile with a live native-messaging failure of **any other**
  cause is now visible via the `handoff failed` log line, not silent.
- ABDM coexistence remains a race with no priority API (unfixable; see the
  previous section).
- FF-0013 remains OPEN until the owner confirms an ordinary Edge download
  with ABDM disabled.

# 15 — FF-0013: browser download interception (Edge)

Symptom: with Gannet enabled, an ordinary HTTP/HTTPS file download in Microsoft
Edge did not reach Gannet. With AB Download Manager enabled, downloads went to
ABDM; with ABDM disabled, nothing appeared to happen and Gannet received
nothing.

Status: **root cause found and fixed (extension build 0.5.10). FF-0013 stays
OPEN pending the owner's manual verification in Edge — see "Manual
verification" below. Nothing is closed or accepted here.**

## Research findings (official documentation)

- **Downloads API** — `chrome.downloads.onCreated` fires with a `DownloadItem`
  the moment a browser download begins; `downloads.cancel(id)` cancels it;
  `onChanged` reports state transitions; `onErased` removes the entry from
  history. There is **no API to set priority between two extensions that both
  listen for the same download**; both observers receive the event and either
  can `cancel()`.
  Source: https://developer.chrome.com/docs/extensions/reference/api/downloads
- **Native messaging** — manifest written to an absolute path, HKCU registry
  key points the browser at the manifest; `allowed_origins` (no wildcards)
  enumerates extension IDs permitted to connect; each message is 4-byte
  little-endian length + UTF-8 JSON; `sendNativeMessage` spawns the host per
  message and treats the first host message as the response. Mismatched
  origins are rejected before the host process runs.
  Source: https://developer.chrome.com/docs/extensions/develop/concepts/native-messaging
- **Service workers** — MV3 workers idle-terminate after ~30 s of inactivity;
  queued events wake them; global state must live in `chrome.storage`. The
  replay of historical download events on worker start is the mechanism
  behind the "seen IDs" bookkeeping in `background.js`.
  Source: https://developer.chrome.com/docs/extensions/develop/concepts/service-workers/lifecycle
- **Permissions** — the extension declares `downloads`, `webRequest`,
  `nativeMessaging`, `cookies`, `tabs`, `storage`, `scripting`, `contextMenus`.
  See https://developer.chrome.com/docs/extensions/develop/concepts/declare-permissions
  and Microsoft Edge's Chromium-compatible extension model:
  https://learn.microsoft.com/en-us/microsoft-edge/extensions-chromium/

## What was wrong

Intercepted captures that depend on recognizing a file extension or an
"opaque" MIME type. An ordinary file response frequently arrives as
`application/octet-stream` with a generic name, or as an authenticated download
with no extension at all — in those cases `isCapturableUrl()` returned false at
BOTH choke points:

1. the click takeover (`takeover.js`) — only `<a>` clicks whose URL matched
   the File-types list were intercepted, so the browser swallowed the click
   and created a ordinary browser download, and
2. the `downloads.onCreated` fallback (`background.js`) — after
   `settleOpaqueDownload()` could not map anything to the policy list, the
   item was remembered as "seen" and **silently ignored** (browser continues
   its own download; Gannet never hears about it).

Evidence gathered in an **isolated headless Edge + fresh profile + unpacked
connector 0.5.9** on a local fixture server (`Content-Disposition` variants,
redirects, query-token URLs, cookie-protected fixture):

| Fixture link | 0.5.9 result | 0.5.10 result |
|---|---|---|
| direct .txt (inline) | captured → Gannet | captured → Gannet |
| .txt with `Content-Disposition: attachment` | captured → Gannet | captured → Gannet |
| direct .zip / .pdf | captured → Gannet | captured → Gannet |
| redirect → .zip | captured via `onCreated` (browser path) | same |
| URL with query tokens | captured → Gannet | captured → Gannet |
| extensionless attachment (`Content-Disposition: attachment`) | **NOT captured** (media scanner noted it; policy gate rejected) | **captured → Gannet** |
| authenticated `.bin` attachment (cookie required) | **NOT captured** | **captured → Gannet** |

The host is healthy end-to-end: capture-guard log showed `explicit-accepted
source=action host=ubuntu.com` and the same pipe delivers link/browser/action
captures today. Native messaging allow-list validation is correct as well —
the extension id derived from the shipped `key` in `manifest.json`
(`haeddpbbkachpmpefgcpcpifedljcicm`) exactly matches the installed native host
`allowed_origins`, verified independently from the key bytes with two separate
implementations.

## Why ABDM won and why ABDM-off looked like "nothing"

- **ABDM ON**: both extensions observe the same browser download. The race
  between two `onCreated` handlers decides who captures first, and there is no
  priority API that would make Gannet deterministic here. ABDM (an existing,
  working installation) won; Gannet never got the item.
- **ABDM OFF**: the extension followed the policy gate. Links outside the
  File-types list (extensionless/authenticated octet-stream downloads) were
  never handed to Gannet, and remaining type-listed links raced with Edge's own
  download prompt; an Edge prompt or silently-downloading browser window makes
  it appear that "nothing happened".

This is not fixable by demanding OS-level priority between two download
managers — it must be solved by making Gannet's acceptance logic a superset of
"the browser is downloading a file".

## The fix (0.5.10)

`extension/background.js`:

1. New `Content-Disposition` watcher (`webRequest.onHeadersReceived`, all
   request types, `responseHeaders`): any response declaring `attachment` is
   recorded in a bounded per-URL cache (`attachmentUrlCache`, TTL 2 min,
   cap 256, origin+path only in memory for logging).
2. `isCapturableUrl()` gained a `forceAttachment` parameter: a noted attachment
   is captured even without any type match. **User exclusions are still
   authoritative** — exclusion always wins.
3. `downloads.onCreated` (`onBrowserDownload`) now honors the attachment
   signal (both before and after the opaque-settle poll), so an extensionless
   authenticated file reaches Gannet instead of silently passing to the
   browser.
4. Structured decisions are logged with query strings redacted
   (`origin + path` only): `decision` ∈ {`ignored`, `stale`, `fallback-pass`,
   `accepted`, `handoff-failed`} with `reason`, `host`, `attachment` — tokens
   and signed query material are never logged.
5. Version bumped to **0.5.10** (chromium + firefox; `dist/` zips rebuilt and
   identical to the release sources; the offline package's fixture copies are
   synced).

Not changed by design: click-time takeover behavior, YouTube/media capture,
the File Info dialog path, duplicate handling, or the ABDM installation.

## ABDM coexistence — honest limits

With ABDM enabled, Chromium delivers `onCreated` to both extensions and there
is **no documented mechanism to give Gannet deterministic priority**. Consequences:

- With both enabled, the winner of the race varies by site and timing.
  Disabling ABDM (or Gannet) for sites you want the other to handle is the
  reliable configuration — Edge's extension page is the switch.
- Do not interpret "ABDM received the download once" as Gannet failing; with
  ABDM enabled, mixed outcomes are the current rule. **Gannet is guaranteed a
  capture only when ABDM is disabled.**
- No conflict warnings are injected into pages (would require new permissions).

## Diagnostics

Decisions are logged in the service worker console:
`[Gannet] download decision {decision, reason, host, attachment}` — reasons:
`type-match`, `attachment`, `stale`, `fallback-marked-url`,
`fallback-marked-tab`, `not-capturable`, `host-unreachable`, `empty-reply`,
`<host error>` (capped 64 chars). Host/name/slot previews only; signed query
strings are never printed. Full-token logging is intentionally impossible.

## Known unsupported scenarios

- POST/form-submitted downloads (extension cannot intercept non-GET bodies into
  files from pages using `XHR`/`fetch` streams — those never create a
  `DownloadItem`).
- Downloads initiated entirely inside iframes whose response headers the
  extension cannot read (`webRequest` still observes them when host
  permissions match; cross-origin media with cookies requires the current
  `host_permissions`).
- Links whose response is served from a **browser-internal page**
  (`edge://`, `chrome-extension://`) — not intercepted.
- Two download managers racing: one wins (see above).
- Extension service worker terminated between click and capture attempt:
  the content-script fallback falls back to normal navigation; the browser
  then starts the download and `onCreated` (which wakes the worker) captures
  it. A gap exists only if the worker cannot wake in time — untestable in
  this session; documented, not claimed.

## Verification (this environment)

- Isolated Edge (`--headless=new --user-data-dir=<fresh> --load-extension=<repo>`),
  fresh profile, local fixture server, mock `Gannet.Capture` pipe listener, all
  9 fixture classes re-tested → all now captured; the 2 previously failing
  cases pass via the attachment path.
- `node --check extension/background.js` OK; extension unit tests
  (`media-policy`, `special-keys`): green.
- Firefox and Chromium `dist/` zips rebuilt from the exact release sources
  (hashes verified against the folder).
- **Not verified here**: actual behavior in your logged-in Edge profile,
  Edge's dangerous-file prompt (`.exe/.apk`), ABDM coexistence, YouTube panel
  in a real browser, Sandbox or installed-host round-trip. All remain owner
  manual verification.

## Manual verification (owner, Edge)

1. Options → check `[Gannet]` console *(chrome://extensions → Gannet connector →
   service worker → Console)* → click fixture/any normal download link with
   ABDM **disabled**:
   - expect `download decision … "decision":"accepted"…`
   - expect Gannet File Info dialog (or capture if the dialog is OFF)
   - expect no leftover partial in Edge's download bar
2. Extensionless attachment (any authenticated `.bin` from a real site).
3. ABDM enabled → observe the race outcome per site; document rather than
   restart the cycle.
4. ABDM disabled → every fixture case above should succeed as in the isolated
   run.
5. Record `Results/screenshots/FF-0013-*.png` and report — no criterion will be
   closed automatically.


## Fresh-sandbox acceptance (owner, 2026-11-09)

The rebuilt portable package launched from Windows Sandbox with the corrected
PDF fixture (670 B valid structure), exposes 9/9 FF-0013 routes, and the launcher
auto-registers the Edge native host (manifest verified: name/type/path/origins
all present, HKCU key points at the correct manifest).

Owner-verified passes in this sandbox:

- **Primary FF-0013 takeover**: clicking `attachment.pdf` on the FF-0013 fixture
  page opens the Gannet Download File Info dialog in front of Edge with the
  correct URL, filename (`attachment.pdf`), 670 B size, populated category and
  save location, and Start Download available.
- **FF-0005 regression** (YouTube panel) - still works with this connector.
- **FF-0002 regression** (drop browser link on the floating basket -> File
  Info opens in front of the browser) - still works.
- **FF-0006** (Add Later reuses provisional row; Cancel leaves no provisional
  row) - previously accepted and unchanged on this build; not re-run.

Evidence is consolidated under FF-0013's Release sign-off document; it is not
committed under the repo's `.featureforge/` convention.

FF-0013 remains OPEN for explicit human closure.


## Owner sign-off (2026-11-09)

**FF-0013: PASS - OWNER ACCEPTED.**

Owner decision (this session, after fresh-sandbox acceptance):

- Release scope and verification gates remain as documented here.
- FF-0005 (YouTube media): PASS.
- FF-0002 (floating basket drop): PASS.
- FF-0013 primary path: attachment.pdf click opens File Info in front of Edge
  (owner-verified at HEAD 595aa3d / 850a529).
- Nine-fixture matrix: PASS.
- FF-0006: previously accepted; not rerun this cycle.
- AC-126, AC-127, AC-128, AC-129, AC-132 remain flagged as requiring fresh
  manual evidence; they have not been re-verified at this HEAD and must stay
  labeled as needing fresh manual runs before any future audit is treated as
  clean.
- Firefox runtime, Opera runtime, ABDM coexistence, and FF-0006 fresh check:
  NOT claimed, NOT signed off.
- Package acceptance was validated against the portable build shipped in
  `C:\REA\Gannet-Manual-Testing.zip` (565 files, SHA-256
  B3339A891EDC712690F23A6D1886AC8C0B70AFFEC12B6868DB9E773239D3877F).

FF-0013 closure is approved for the current 0.5.11 line.
