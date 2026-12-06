# TASK 0.94 — REAL-ENGINE trigger / harness disclosure (F22 Site Grabber recursive crawler)

No self-acceptance. These are measured evidence artifacts only; owner/reviewer acceptance is pending.

## Outcome

| DP | Verdict | Source scenario(s) |
|---|---|---|
| DP-07 (load-bearing, GOV-83-03/G14) | **PASS** | `scenario-edge-dispatch` + `scenario-depth-robots` |
| DP-08 | **PASS** | `scenario-depth-robots` + `scenario-edge-dispatch` |
| DP-09 | **PASS** | `scenario-depth-robots` + `scenario-edge-dispatch` |
| DP-10 | **PASS** | `scenario-depth-robots` + `scenario-breadth` |
| DP-11 | **PASS** | `scenario-user-stop` |
| DP-12 | **PASS** | `scenario-depth-robots` + `scenario-breadth` |
| **Overall** | **PASS** | 6 PASS / 0 NOT PROVEN / 0 QUALIFIED; 6 REAL-ENGINE rows, all composition `shipped` |

Machine-readable package: `docs/evidence/TASK-0.94/integration/Q94-engine-proofs.json` (schema
`TASK-0.94/REAL-ENGINE/v1`). Per-DP notes: `docs/evidence/TASK-0.94/deskpet/DP-94-07/observed.md`
… `DP-94-12/observed.md`, generated verbatim from the measured JSON. Raw witnesses:
`docs/evidence/TASK-0.94/deskpet/raw/scenario-*.json` (4 files).

## Production files touched by this evidence package

The shipped hook was **genuinely insufficient** for two load-bearing facts: (a) it never exercised the
user-stop journal path (`StopCrawl(user_stop)` → `grabber.crawl_stopped`), and (b) it drove the shared
crawl method directly, so the literal shipped **static edge** traversal was only a source-level claim.
A **TEST-MODE-ONLY** extension was therefore added. Only two production files were touched, both
already part of the TEST-MODE-ONLY trigger surface:

1. **`src/Gannet.Shell/GrabberUiSmoke.cs`** (SHA-256 before
   `2C16C25F1E2D27EAFA4F06EF58E1BF150D22B37A2A77E99476A8C5586F9FC736`, after
   `F0D9010182B0760C7AEFADB05C92B19297D87D9F9BC754C81095FBDDD176A7C1`) —
   - added optional parameters `bool userStop = false, bool viaEdge = false`;
   - added report fields `USER_STOP_ARG`, `VIA_EDGE_ARG`, `STATIC_EDGE_SUBSCRIBER_COUNT` (a runtime
     readback of `GrabberUiHost.GrabberCrawlRequested.GetInvocationList().Length`, not an assumption);
   - added the DP-11 block that calls the **shipped** `host.StopCrawl(projectId, GrabberFacts.StopUser, 0)`
     and reads back the `grabber.crawl_stopped` delta and verbatim `evidence_json`;
   - added the DP-07 block that publishes the pre-crawl intent on the **shipped static delegate**
     `GrabberUiHost.GrabberCrawlRequested` and awaits the **shipped service's own `CrawlPublished`
     event** (bounded 120 s `Task.WhenAny`, no polling), so the real `MainWindow.OnGrabberCrawlRequested`
     handler drives the same shared `RunGrabberUiCrawlAsync` method.
   No new engine, stop path, delegate, handler, download path, timer, polling loop or background task.
2. **`src/Gannet.Shell/App.xaml.cs`** (SHA-256 before
   `095E7713BD077CB4D519883D9236F6ECD1B2282159084F0BFB482A65B875AF50`, after
   `3F144ED90B1C7BB1967692EE186E5A3792F462F8B15EF1224FBCA7D705C41AB1`) — four minimal edits:
   declare `smokeGrabberUiUserStop` and `smokeGrabberUiViaEdge`, two `case "..."` parser arms, and pass
   the two flags as the fifth/sixth `AutoSmokeGrabberUiAsync` arguments. The existing gate at
   `App.OnStartup` is unchanged: the call site requires `--smoke-grabber-report` **AND**
   `--smoke-grabber-url` **AND** `testModeRequested` **AND** `ProfileRoot.TestModeEnabled`.

No other production file was edited, added or deleted by this package. All other `src/` changes
visible in `git status` were already present before this session (owner's uncommitted work); Git was
used **read-only** (`status`) — no commit, stage, checkout or revert. The frozen spec was not edited.

**Inertness in normal runs:** every new member lives in a method called exclusively from that gated
`OnStartup` branch. Parsing extra CLI tokens is harmless when absent. No C1 registration, no Gate
call, no flag, no new crawler engine, muxer, probe or download path.

## Exact CLI switches (verbatim from the raw witnesses)

```
Gannet.Shell.exe --test-mode --test-profile <disposable-root> \
  --smoke-grabber-report <disposable-root>\grabber-ui-report.json \
  --smoke-grabber-url http://127.0.0.1:<port>/index.html \
  --smoke-grabber-depth 3 --smoke-grabber-breadth 100

Gannet.Shell.exe --test-mode --test-profile <disposable-root> \
  --smoke-grabber-report <disposable-root>\grabber-ui-report.json \
  --smoke-grabber-url http://127.0.0.1:<port>/index.html \
  --smoke-grabber-depth 3 --smoke-grabber-breadth 2

Gannet.Shell.exe --test-mode --test-profile <disposable-root> \
  --smoke-grabber-report <disposable-root>\grabber-ui-report.json \
  --smoke-grabber-url http://127.0.0.1:<port>/index.html \
  --smoke-grabber-depth 3 --smoke-grabber-breadth 100 --smoke-grabber-user-stop

Gannet.Shell.exe --test-mode --test-profile <disposable-root> \
  --smoke-grabber-report <disposable-root>\grabber-ui-report.json \
  --smoke-grabber-url http://127.0.0.1:<port>/index.html \
  --smoke-grabber-depth 3 --smoke-grabber-breadth 100 --smoke-grabber-via-edge
```

Shipped switches used unchanged: `--test-mode`, `--test-profile`, `--smoke-grabber-report` (**shared
with the LEGACY grabber smoke — the legacy path is unchanged when `--smoke-grabber-url` is absent**),
`--smoke-grabber-url` (**the NEW F22 path is selected by the PRESENCE of this switch**),
`--smoke-grabber-depth` (default 3), `--smoke-grabber-breadth` (default 100). Added by this package:
`--smoke-grabber-user-stop` and `--smoke-grabber-via-edge` (both boolean, both off by default, both
TEST-MODE-ONLY, both disclosed above).

## Fresh Release build

`C:\Users\Akash\.dotnet\dotnet.exe build C:\REA\Gannet\Gannet.sln -c Release -o
C:\Users\Akash\AppData\Local\Temp\opencode\q94-shipped` — **0 errors** (only pre-existing nullable
warnings in `DownloadManager.cs:4134-4135`, test warnings and the expected solution-level `-o`
notice). The UTF-16 string `--smoke-grabber-user-stop` and `--smoke-grabber-via-edge` were verified
present in the built `Gannet.Shell.dll`. No process not started by the harness was stopped.

| Artifact | SHA-256 |
|---|---|
| `Gannet.Shell.exe` | `8068ae074984a202a88673c22bc1d6c480ec921761031845da120487f62fa606` |
| `Gannet.Shell.dll` | `4098c359c78ccdcf13a3a128644d2a5f19556aaf2b22a0bae73899859d62d82f` |
| `Gannet.Core.dll` | `353aaa1960d98f20145ad085c53377bd9daf6b1b989a11613708daf0c664dbbe` |

The `Gannet.Shell.dll` hash is the objective proof that the extended hook compiled into the shipped
build; it differs from the pre-extension build because of the two test-mode fields.

## Harness and profiles

- Disposable harness: `C:\Users\Akash\AppData\Local\Temp\opencode\q94-engine-harness\`
  (`harness.py`, `generate_evidence.py`, `measured.json`, `generated/site/` + `site-manifest.json`).
  Readback is exclusively of the shipped app's own artifacts (smoke report, `<profile>\grabber\*.json`,
  `downloads.json`, `journal\observer-journal.db grabber.*` rows) plus per-scenario loopback HTTP
  request counters. Counters were reset before each case and snapshotted at report time, after the
  download settle and after a 3 s idle window.
- Profiles created with `dotnet run --project ...\mkprofile\mkprofile.csproj -c Release -- <name>`.
  `%LOCALAPPDATA%\Gannet` (production) was never opened.

| Scenario | mkprofile name | Disposable profile root |
|---|---|---|
| scenario-depth-robots | `q94f-depth-robots` | `C:\Users\Akash\AppData\Local\Temp\Gannet-TestRuns\e94a9c5e38fb49848342f85a27c81a3d` |
| scenario-breadth | `q94f-breadth` | `C:\Users\Akash\AppData\Local\Temp\Gannet-TestRuns\64e00d3810c24f99bfb5cd9bcaf9048c` |
| scenario-user-stop | `q94f-userstop` | `C:\Users\Akash\AppData\Local\Temp\Gannet-TestRuns\10c4feeb863f41318a755625cbad7c2b` |
| scenario-edge-dispatch | `q94f-edge-dispatch` | `C:\Users\Akash\AppData\Local\Temp\Gannet-TestRuns\ee3fa0cd788f4ed38961d6b1bbe2aa8b` |

- All `captured_utc` / journal timestamps are the harness host clock observed at run time
  (`time.gmtime()`, 2026-11-22 UTC). The workspace "today" is 2026-11-23; recorded as observed, not
  reconciled.

## Site / stream source disclosure (INJECTED_SOURCE — a source, never a tier)

The harness served a real static HTTP tree over loopback (port recorded per run in the raw witnesses):

| Path | Content type | Purpose |
|---|---|---|
| `/robots.txt` | `text/plain` | Real `User-agent: *` / `Gannet-Grabber/0.1`, `Disallow: /secret/` |
| `/index.html` | `text/html` | Seed (depth 0), links to level 1, MP4, and two disallowed paths |
| `/level1.html` | `text/html` | Depth 1 → level 2 + MP3 |
| `/level2.html` | `text/html` | Depth 2 → level 3 + ZIP |
| `/level3.html` | `text/html` | Depth 3 → level 4 (out of scope) |
| `/level4.html` | `text/html` | Depth 4 — must not be discovered with max depth 3 |
| `/secret/blocked.html`, `/secret/blocked.zip` | `text/html`, `application/zip` | robots-disallowed, linked from seed — must receive zero requests |
| `/media/sample.mp4`, `/media/sample.mp3`, `/media/sample.zip` | `video/mp4`, `audio/mpeg`, `application/zip` | Real container bytes, synthetic content |

SHA-256, byte counts and first-16-hex of every served resource are in `site_manifest` in each raw
witness and in `Q94-engine-proofs.json`. **INJECTED_SOURCE labels the seed URL/site SOURCE only — it
is never a tier.** The HTML content and media payloads are synthetic; the real work (breadth-first
crawl, depth counters, MaxPages/MaxFiles bounds, robots.txt parsing/enforcement, same-domain scope,
GrabberProjectStore persistence, journal events and AddDownloadAsync normal-file rows) is entirely
the shipped engine's, with no injected engine code, no bypass switch and no pre-filtering of the HTML.

## Measured headline values (verbatim in the JSON / raw witnesses)

| Fact | depth-robots | breadth | user-stop | edge-dispatch |
|---|---|---|---|---|
| `DONE` / `ERR` | 1 / "" | 1 / "" | 1 / "" | 1 / "" |
| `STATIC_EDGE_SUBSCRIBER_COUNT` | 1 | 1 | 1 | 1 |
| `EDGE_DISPATCH_INVOKED/COMPLETED` | — | — | — | true / true |
| Persisted pages / files | 4 / 7 | 2 / 2 | 0 / 0 | 4 / 7 |
| Discovered page depths | 0,1,2,3 | 0,1 | none | 0,1,2,3 |
| `PERSISTED_TRUNCATED` | false | **true** | false | false |
| `DOWNLOAD_TARGET_EXTENSIONS` | .html,.mp3,.mp4,.zip | .html | none | .html,.mp3,.mp4,.zip |
| HTTP GET /level4.html | 0 | 0 | 0 | 0 |
| HTTP GET+HEAD /secret/* | 0 | 0 | 0 | 0 |
| HTTP GET /robots.txt | 1 | 1 | 0 | 1 |
| Journal started / stopped / exhausted | 1 / 0 / 1 | 1 / 0 / 1 | 1 / 1 / 0 | 1 / 0 / 1 |
| Result stop reason | scope_exhausted | scope_exhausted | **user_stop** | scope_exhausted |
| Counters after 3 s idle | unchanged | unchanged | unchanged | unchanged |

The breadth case fills MaxFiles=2 with the two page-file candidates before media probes are admitted,
so no media extension appears there — that is the shipped bound acting, disclosed rather than hidden.
The user-stop case made **zero** HTTP requests: the shipped cancellation token aborted
`GrabberCrawler.CrawlAsync` before any fetch. The HTTP counters are per scenario (reset before each
case), cumulative only within a case, and identical at report time / after settle / after the idle
window — evidence of no re-fetch, re-crawl or polling.

## Spec / arithmetic context (recorded, not re-measured)

- Task context quotes spec **v1.1**, SHA
  `4C926A905B047C75592BDF5F138736EF2F60F869C3E99F06F6A9E6CC46743515` (§0 ACCEPTED).
  `docs/evidence/TASK-0.94/spec-freeze.txt` records the v1.1 re-freeze after AD-94-01 (F16 → F22
  allocation) and §6 = **6 UI / 6 REAL-ENGINE / 8 API = 20** with matching enumeration (CR-93-04
  lesson applied — no arithmetic discrepancy). The spec was not edited or re-measured by this package.
- Arithmetic context per task (not re-measured): Core **2717** = 2609 + 49 Task093 methods + 59
  pre-existing owner tests.

## Honest limitations

- The served site is synthetic CONTENT with a real link/robots/media structure; INJECTED_SOURCE is a
  source label, never a tier. All six DPs are tier `REAL-ENGINE`, composition qualifier `shipped`.
- The user stop is requested immediately after intent publication (deterministic, before any fetch)
  rather than mid-page-fetch; it still exercises the shipped `StopCrawl → CTS.Cancel →
  GrabberCrawler.CrawlAsync` chain with no new stop path, timer or background task.
- The default smoke awaits the shared shipped method directly; literal static-edge traversal is
  evidenced by the separate `--smoke-grabber-via-edge` scenario (`EDGE_DISPATCH_*` fields). No new
  delegate or handler was introduced.
- The shipped crawler sends a HEAD probe to a page-shaped link beyond the depth bound
  (`HEAD /level4.html = 1`) before declining it as a download; no GET, discovery or download
  occurred. This is disclosed rather than claimed as zero network activity.
- The hook fields `NO_POLLING_LOOP`, `NO_BACKGROUND_CRAWL`, `NO_NEW_DOWNLOAD_PATH` and
  `STREAM_ROW_REUSED` describe the shipped composition; the runtime evidence for "no polling" is the
  unchanged HTTP counter across the idle window, not the constants alone.
- NO self-acceptance; owner/reviewer acceptance pending.
