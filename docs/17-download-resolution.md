# 17 — Download resolution: Add URL and basket resolve the real resource

Status: **implemented; automated coverage green; sandbox verification
scripted; owner acceptance pending.**

Date: 2026-11-10. Baseline: `850a529` + `595aa3d` + `b3fa867` (FF-0013,
owner-accepted). This work ships on top of that baseline; nothing about the
FF-0013 interception pipeline was rewritten.

## The defect, precisely

Add URL with the Ubuntu download thank-you URL

    https://ubuntu.com/download/desktop/thank-you?architecture=amd64&lts=true&version=26.04.1

downloaded an ~86.7 KB `text/html` page named `thank-you` instead of the
ISO. The basket drop eventually arrived at the right file (the browser
starts the real navigation), but Add URL had no such path: Gannet treated
whatever bytes the URL pointed at as the download.

Root cause chain, source-verified:

1. `SegmentedDownloader.ProbeAsync` (HEAD) returns `Content-Length` as
   `DownloadJournalData.TotalSize` regardless of `Content-Type`. The
   server answers that HEAD with 200 and ~86.7 KB — that is an honest
   answer to "how big is the HTML?", and nothing in Gannet asked a second
   question ("is this the file the user wants?").
2. `FileInfoDialog.BeginProbe` fed that probe straight into the
   filename/size/state display ("86.7 KB, resumable, name `thank-you`")
   and straight into the eager/confirmed transfer.
3. No HTML-landing detection existed on that path, so no anchor was ever
   inspected and the ISO link on the page was invisible to Gannet.

The fix is not a special case for Ubuntu: HTML responses are now treated
as landing pages by definition, and the file behind the landing page is
resolved through a canonical engine shared by every entry point.

## What the Ubuntu page actually does (observed 2026-11-10)

- `GET https://ubuntu.com/download/desktop/thank-you?architecture=amd64&lts=true&version=26.04.1`
  → **HTTP 200, ~86.7 KB, `Content-Type: text/html; charset=utf-8`**.
- Inside the HTML:
  - `<noscript><meta http-equiv="refresh" content="3;url=https://releases.ubuntu.com/26.04.1/ubuntu-26.04.1-desktop-amd64.iso" /></noscript>`
  - `<a href="https://releases.ubuntu.com/26.04.1/ubuntu-26.04.1-desktop-amd64.iso">download now</a>`
  - No script-executed download URL; the link is discoverable by static parsing.
- `HEAD https://releases.ubuntu.com/26.04.1/ubuntu-26.04.1-desktop-amd64.iso`
  → **HTTP 200, `Content-Type: application/x-iso9660-image`, `Content-Length: 6,482,409,472`, no `Content-Disposition`** (filename derives from the URL path basename: `ubuntu-26.04.1-desktop-amd64.iso`), `Last-Modified: 26 Aug 2026`.

Ordering-of-origin distinction kept throughout the code and docs:

- **original input URL** — what the user pasted/dropped (thank-you page),
- **landing URL** — the HTML document (same as input here),
- **redirect chain** — followed automatically, recorded, loop-guarded,
- **final resource URL** — what actually transfers (`releases.ubuntu.com/...iso`).

The dialog shows the first and the last distinctly. The HTML page itself is
never offered as the download without an explicit operator decision.

## The engine (`src/Gannet.Core/Engine/DownloadResolver.cs`)

`DownloadResolver.ResolveAsync(HttpClient, Uri, CancellationToken)` →
`DownloadResolution`:

    OriginalUrl, FinalUrl, RedirectChain, Kind,
    ContentType, FileName,
    ContentLength (exact bytes, −1 when unknown),
    AcceptRanges, Candidates (verified, scored),
    Diagnostic

`Kind` values: `Direct`, `LandingResolved`, `Ambiguous`, `Unclassified`,
`AuthenticationRequired`, `Failed`, `Cancelled`.

Pipeline:

1. Scheme gate: `http`/`https` probe; `ftp`/`sftp` pass through to the FTP
   client untouched; anything else is rejected outright.
2. HEAD probe with automatic redirect following (loop-detected by URL
   revisit, depth-capped at 20). Non-success/refused HEAD → one-byte
   Range-GET fallback (servers that reject or black-hole HEAD still resolve).
3. Response classification:
   - `text/html` / `application/xhtml+xml` → landing path;
   - other types → **Direct** (ContentLength kept exactly, or −1 when
     unknown; never invented);
   - no Content-Type, no Content-Length and no filename → **Unclassified**
     (blocking).
4. Landing path: bounded `GET` (1 MiB, 10 s), regex-structured extraction of
   - `<meta http-equiv="refresh">` URLs (including inside `<noscript>`),
   - every `<a href>` with its inner text (tags stripped) and `download`
     attribute,
   relative URLs resolved against the final page URL; asset-like links
   (css/js/images/fonts/html/xml/json…) discarded.
5. Candidate scoring (deterministic, no site-specific rules):
   - +100 for a direct-downloadable extension (`.iso`, `.img`, `.zip`,
     `.exe`, `.msi`, `.apk`, `.tar.*`, `.deb`, `.rpm`, …; `.torrent` is
     scored but lower at +60),
   +20 anchor text with intent words (`download`/`get`/`install`),
   +10 intent nouns (`iso`/`image`/`64-bit`/`desktop`),
   +25 `download` attribute,
   +15 `release`/`cdimage`/`mirror` in the URL,
   +30 per input-query token (e.g. `architecture=amd64`) found in the
   candidate URL — preserves the user's architecture/version choice,
   +200 for a meta-refresh declared target.
6. Verification: the best ≤ 4 candidates are probed (HEAD → Range
   fallback). A candidate counts only when its probe returns non-HTML.
   Ties within 10 points → **Ambiguous** (the user picks; nothing is
   queued). Verified single winner → **LandingResolved** with final
   metadata (filename from `Content-Disposition` first, else the final URL
   basename; length from the probe, else −1).
7. Access control errors (401/403) surface as **AuthenticationRequired**;
   anything else unverifiable is **Failed** with a reason. Both block
   Start/Add Later. The HTML page itself can only be queued after an
   explicit "Page anyway" click.

No scripts are executed. No redirect egress happens beyond ordinary HTTP.
Range-requesting probes never exceed 1 byte reads. The 6,482,409,472-byte
ISO is verified by HEAD metadata only — Gannet never downloads it to learn
its size.

## Entry-point parity (the actual requirement)

Both flows end up in the **same** `FileInfoDialog`:

- Add URL → `OnAddUrl` → `OpenFileInfoDialog(null, …)` → `FileInfoDialog`.
- Basket → `OfferDroppedData` → `OpenFileInfoDialog(url, …, basketOwner)`
  → same dialog.
- Browser capture with "Show Start Download Dialog" off → `CaptureUrl` →
  `AddCapturedUrlAsync` → same `DownloadResolver` with the capture's
  cookies/UA/Referer, legacy fallback on resolver failure (browser
  captures must never be dropped because metadata could not be verified).

Inside the dialog, `BeginProbe` delegates entirely to the resolver for
http(s); the FTP path is unchanged (protocol client, RFC listing). The
resolution state machine:

    input received → identifying → resolved | ambiguous | blocked
                                           ↓              ↓
                                     user confirms    reason shown,
                                     Start (enabled)  Start disabled,
                                                      Retry / Page anyway

Additions to `Download File Info`:

- Fixed-height (64 px) "identification" row under the URL combo: state
  line + detail line (resolved destination `→ <final URL>`, or the
  failure reason). Collapsible in-place candidate combo for the Ambiguous
  case. Fixed height — async updates never reflow the window.
- Original URL stays in the URL combo (the user's input); the resolved
  destination renders as text with the full URL in the tooltip. Both are
  visible and separately inspectable at once.
- Start Download and Add Later are disabled until resolution succeeds
  (or the operator explicitly clicks "Page anyway"); blocked states can
  never be bypassed by keyboard (`IsDefault` button is gated too).
- "Retry" re-runs resolution with the current auth fields;
  "Page anyway" queues the landing page unverified, by explicit decision.
- Eager pre-transfer (`StartImmediatelyWhileInfo`) starts only after
  resolution succeeds and receives the **resolved** URL; adoption still
  requires matching URL/dir/name/auth, so adoption behavior is unchanged.
- Result carries `SourceUrl` (the pasted URL) so history stores what the
  user typed, while the row/URL used by the engine is the resolved
  destination; `UrlHistory` semantics unchanged otherwise.

## Popup integrity

- `FileInfoDialog` clamps itself in `OnSourceInitialized` to the monitor
  work area (`WindowWorkArea.ClampIntoView`): nearest-monitor detection,
  taskbar excluded, negative coordinates and mixed DPI respected, window
  shifted by the minimum amount needed. Nothing, including a 520 ×
  full-content window on a 175 %-scaled secondary monitor, is left
  partially off-screen at first paint.
- The window's vertical size does not change during async updates — the
  identification row is a fixed 64 px and the candidate combo replaces
  (does not accompany) the detail line.
- Width is fixed at 520 px as before; anchor growth is top-anchored.
- Native `MessageBox` fallback removed; invalid input now surfaces as an
  inline hint in the same identification row — no second, grey/classic
  window appears in this flow.

## Automated coverage

- `src/Gannet.Core.Tests/LandingFixtureServer.cs` — deterministic loopback
  fixture duplicating the landing-page shape (~86.4 KB `text/html`,
  noscript meta refresh, plain anchor, ISO advertised with
  `application/x-iso9660-image` and `Accept-Ranges: bytes`; a
  `meta-landing`, `multi-landing` (two equally-scored ISOs), `broken-landing`
  (404 candidate), `js-only`, `login`, `redirect-to-landing`, a double
  redirect loop, a cross-ISO host, a HEAD-refusing (405) ISO endpoint, a
  Content-Disposition ISO endpoint and a no-Content-Length endpoint.
- `src/Gannet.Core.Tests/DownloadResolverTests.cs` — 19 tests:
  direct file, landing resolution, redirect chain, meta refresh, ambiguous
  tie, query-token disambiguation, signed-URL query preservation,
  Content-Disposition precedence, HEAD-rejection Range fallback, missing
  Content-Length (`-1`, never invented), JS-only page, login page, broken
  candidate, scheme rejection, cross-domain candidate, candidate-finder
  unit test, cancellation passthrough.
- Full suite: **493/493 green** (474 pre-existing + 19 new). Release
  build: 0 warnings, 0 errors.

## What this does *not* do

- No Ubuntu filename, size, host or URL is special-cased anywhere; the
  6,482,409,472 value appears only in a loopback test fixture and in
  documentation, never as a product constant.
- Landing pages whose download link exists only in JS are reported as
  unsupported (Failed with reason). Honest refusal > fake resolution.
- Authentication-protected resources resolve only with the credentials the
  user supplies; an unauthenticated login page is never reported as
  "resolved".
- The installer and the accepted 0.5.11 binary remain untouched. The
  fixture routes in `Start-FixtureServer.ps1` are test doubles; the
  download engine itself was not weakened or bypassed anywhere.

## Verification status

- Build: 0 warnings / 0 errors (Core + Shell, Release).
- Tests: 493/493 (474 pre-existing + 19 new resolver tests).
- Portable package rebuilt from commit `67eeed4` (`Sandbox/Gannet-Portable`).
  ZIP `Results/Gannet-Portable-67eeed4.zip`, SHA-256
  `15ED023C279CC0B9369CCCE11BF4C0F0C8FA7A2C3E628A78EF034F96D2F34A6C`,
  477 entries. WindowsBase.dll carries the real WPF runtime (2,254,632 B);
  Gannet.Host.exe ships self-contained.
- Headless sandbox verification of the dialog path
  (`TestKit/Test-AddUrlResolution.ps1`, fresh Windows Sandbox, 2026-11-10
  00:46): **RESULT=pass**, all 18 assertions green:
  - thank-you landing → resolved `ubuntu-26.04.1-desktop-amd64.iso`,
    2,097,152 B downloaded, store Url = resolved ISO, landing HTML not
    queued, `UrlHistory[0]` = original thank-you URL.
  - thank-you-big (metadata-only ISO) → Add Later accepted, persisted
    `TotalSize=6482409472`, filename = ISO, `/big/…iso` store Url, HTML not
    queued.
  - direct `.iso` → completes with matching metadata.
  Evidence: `Results/AddUrlResolution/SUMMARY.txt` (session log
  `Results/sandbox-session.log`, lines prefixed `resolver:`).
- Real Ubuntu thank-you URL: **NOT RUN by this session** — the owner must
  confirm paste + Start downloads the ISO (Edge test steps in
  `Gannet-Manual-Testing/Docs/MANUAL-TESTS.md`, section **ADDURL**). The
  local fixture reproduces the page shape and ISO metadata exactly; it is
  not a substitute for that confirmation.
- Nine-fixture FF-0013 Edge acceptance: not rerun here (manual, owner-run);
  packaged-extension check reruns clean via `Test-Feature.ps1 -Feature FF-0013`.
