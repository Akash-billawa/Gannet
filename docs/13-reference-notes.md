# Gannet reference notes (IDM -> our independent implementation)

Source: owner-provided local IDM 6.43.15 install. Boundaries (user-set 2026-10-22): use IDM as a technical
reference for features/workflows/architecture/implementation APPROACH; investigate before implementing;
NO decompiling, no copying source / assets / icons / UI strings; translate findings into independently
designed code in our stack (C#/.NET 8/WPF). Registry VALUE CONTENT is not dumped wholesale - only value
NAMES and factual paths/version numbers. Per-feature template: OBSERVED / INFERRED / PLAN / VERIFY.

## M6 — Installation & browser-integration footprint (2026-10-22)

OBSERVED
- Per-machine install at `Program Files (x86)\Internet Download Manager` (74 files, 2 subdirs), main exe ~5.9 MB native Win32, OpenSSL bundled (libcrypto/libssl). Not our model: we keep the agreed per-user, no-admin install.
- Browser capture stack (from file inventory only): kernel network drivers `idmwfp64.sys` (WFP) + `idmtdi64.sys` (TDI) for app-independent capture, per-browser injectors (IE COM/exe monitors, Firefox xpi, "cc handler" + toolbar-button DLLs) - this is the v2 "any-app capture" domain we already deferred with security-friction notes (docs/02 risk 5).
- Modern browser bridge: `com.tonec.idm` registered under HKCU NativeMessagingHosts for both Chrome and Edge - i.e. modern IDM ALSO uses the extension + native-messaging-host pattern we chose for Gannet in M2 (independent confirmation of the architecture, not a copy).
- Everything integration/config related sits per-user in HKCU even though program files are per-machine: config root `HKCU\Software\DownloadManager` (17 subkeys: FoldersTree, Queue, Scheduler, ProxyServers, ProxyPac, WBProxy, Passwords, menuExt, ListSettings, DwnlPanel, IDMBI, maxID, MCN, ConfigTime, SpecialData, SpecialKeys + root values incl. EnableDriver, AppDataIDMFolder, ExceptionServers, per-browser extension tip flags, Firefox extension version markers). Our equivalents live in `%LOCALAPPDATA%\Gannet\{settings,downloads}.json` (own schema). Their models (folder tree per category, queue, scheduler, proxy profile sets, saved site logins, custom context-menu entries) = future Gannet feature backlog to implement our own way.
- Autostart: one HKCU Run value pointing at the main exe. No App Paths entry (HKCU absent). No idm-named scheduled task.
- Start Menu: per-user Programs folder with app shortcut + help/tutorial/license shortcuts.
- Uninstall entry: HKCU `...\Uninstall\<product name>`; value names observed: UninstallString, DisplayName, DisplayVersion, DisplayIcon, Publisher, URLInfoAbout, HelpLink.

INFERRED (for our one-click per-user product bar)
- Per-user install is viable and cleaner: no UAC, config and binaries share a user scope, uninstall is silent. Per Barclays-plan design: install to `%LOCALAPPDATA%\Programs\Gannet` with `app\` + `host\` subdirs; keep user data at `%LOCALAPPDATA%\Gannet` across upgrades (keep data on uninstall, their installer offers that choice too - ours defaults to keep).
- M6's integration core = NM host keys for every DETECTED Chromium-family browser (Chrome, Edge; Firefox later via AMO owner task) + stable extension ids in the generated manifest. We validated our store-id mechanism by reading nothing of theirs: we pin ids via `%LOCALAPPDATA%\Gannet\extension-ids.json` (owner can add store ids without a rebuild).
- Desktop surface expected by users: Start Menu folder (app shortcut + uninstall shortcut), Run-key autostart, Apps & Features entry (NoModify/NoRepair, UninstallString -> installed uninstaller, DisplayIcon). All strings ours.
- `README-recovery.md` in the install dir documents what got installed where + how to fix integration (search order: NM manifest path, HKCU keys, extension presence, shell running) and how to uninstall - dev instructions (register-host.ps1) stay dev-only per product bar.

PLAN
- `src\Gannet.Installer` (WPF, net8.0-windows): two-choice minimal window (Install / Uninstall + status log). Ops in `InstallerOps`:
  Install(layoutDirs) = stop running shell/host; deploy app+host layouts; self-copy installer exe to install root; write NM manifest (host path = installed host exe; allowed_origins from extension-ids.json); register HKCU NM keys per detected browser; Start Menu folder + Gannet.lnk + Uninstall Gannet.lnk; HKCU Run value `Gannet`; HKCU Uninstall\Gannet (NoModify/NoRepair, UninstallString = `"<installed>\Gannet.Installer.exe" --uninstall`); write README-recovery.md.
  Uninstall(sync) = stop processes; remove Run value, NM keys (ours only), uninstall entry, Start Menu folder, NM manifest + extension-ids.json; delete install dir synchronously (smoke) or self-locked-aware delayed rmdir (product run); USER DATA KEPT.
- Scripted checks: `--smoke-install --app-layout <dir> --host-layout <dir> --report <file>` and `--smoke-uninstall --report <file>` write PASS/FAIL per assertion (files, manifest content incl. host path + allowed_origins, per-detected-browser registry default value, lnk, Run value, uninstall entry / their absence).
- Browser detection: standard Program Files paths for chrome.exe / msedge.exe (registry App Paths fallback); register only detected browsers; verify separates detected-but-unregistered (FAIL) from not-detected (SKIP PASS line).

VERIFY
- On-box E2E: run --smoke-install with the Debug output dirs as layouts, expect all PASS (Edge detected; Chrome absent -> skip line), then --smoke-uninstall expecting zero residue; then suite 14/14 (Core untouched). Upgrades: re-run --smoke-install over existing install must remain all PASS.
- `build-installer.ps1` (next chunk) will produce the real single-file payload installer; InstallerOps takes layout dirs, so the embed later only changes how the layout materializes.

## M6b - first-run integration state (Shell self-registration)

OBSERVED: IDM leaves no user-visible "browser not connected" state; its installer
performs all per-user registry work up-front (HKCU Software\DownloadManager tree,
per-browser host registration) and every later launch presumes integration exists.
INFERRED: the shipped product should be zero-touch as well, but dev-run shells and
post-uninstall shell executions must also be able to self-repair - so integration
state must be derivable at runtime (registry + manifest truth), never assumed.
PLAN: Shell-side BrowserIntegration (status/read, register, host-exe resolve,
extension-ids.json origin merge), first-run folder + settings persistence, and a
status-line nudge with a one-click Register until the state is true.
VERIFY (passed live, October 2025 baseline): empty state - settings.json deleted,
NM keys/manifest absent - shell ran first-run clean (FirstRunDone persist, default
folder ensured); status before "not registered (Chrome + Edge detected)";
--smoke-register flipped to "registered for Chrome + Edge"; manifest path + dev-id
origin exact; both HKCU keys exact; suite 14/14.

## M7a - download queue (concurrency gate)

OBSERVED: IDM centralizes scheduling in the queue view: parallel limits, timed
processing, inter-site parallelism rules; the dialog flow probes before enqueueing.
INFERRED: the cheapest correct subset is a per-row FIFO with a global concurrent
slot cap; probe-later-queue-later windows are not needed because the File Info
dialog already probes, and fresh adds can probe while holding their slot.
PLAN: Queued state + DownloadManager gate/pump (Enqueue/Pump/Launch*), manual
resume jumps to front, queued cancel/remove clean, settings MaxConcurrent 1-20,
status-line counters, --smoke-queue sampler for scripted proof.
VERIFY (passed live): three 4 MB loopback downloads - max=1 saga sampled 19 lines
with MAX ACTIVE = 1 and 11 queued-visible samples, FINAL all Completed, byte-exact
files; max=2 saga MAX ACTIVE = 2 across 14 lines, FINAL all Completed; suite 14/14.

## M7b - scheduler (auto-start triggers)

OBSERVED: the local IDM 6.43 install ships HKCU `DownloadManager\Queue` and
`DownloadManager\Scheduler` subtrees (empty on this box - the schedule lives in
the app, not the registry payload); behavioral concepts: idle-time auto-start
of queued/unstarted downloads and daily wall-clock queue processing, once per
day, with restart-required handling for failed rows.
INFERRED: two triggers suffice for v1 - idle (no active run for N minutes and
nothing queued) and daily (HH:MM, once per calendar day). The queue gate already
caps concurrency, so triggering is just enqueueing Paused rows.
PLAN: 1 s monitor; idle clock resets whenever ActiveRuns > 0; triggers enqueue
Paused rows through the existing FIFO; daily uses a persisted last-trigger-date
guard; settings get a Scheduler group; smoke hooks override thresholds with
seconds so tests run fast.
VERIFY (passed live): idle saga - seeded 2 paused rows, exactly one TRIGGER idle
after 8 s idle, both downloads byte-exact, FINAL rows=2 in 16 s; daily saga -
exactly one TRIGGER daily at the configured wall clock (pend stayed 2 for the
whole wait with idle disabled), LastScheduleTriggerDate persisted as today,
FINAL rows=2 in 22 s; suite 14/14. Live-debug trail that mattered: smoke override
assignment order bug (late dispatch branch never applied the idle seconds),
string-enum PowerShell seed rejected by the numeric-enum store, Error rows
re-qualifying causing a 25-trigger retry storm (fixed by scoping to Paused only +
restart-required errors), and junk journal files dead-ending LaunchJournal
(fixed by PrepareResume: unparsable journals are deleted and re-probed).

## M7c - probe-time target-path collision hardening

OBSERVED (original defect, caught by the M7a queue saga): three identical URLs
`/download/f.bin` were delivered as ONE file - add-time planning unique-checked
only against files already on disk, so back-to-back rows all solved to `f.bin`
before any write existed. INFERRED: collisions must be checked against sources
that exist before the first write - (a) claims by other rows (visible at add
time), (b) the filesystem itself (visible only at launch time).
PLAN: MakeTargetPathNamed takes a `taken` set of row paths; AddPendingRow feeds
Rows; RunRowAsync (fresh launches only) re-resolves the target under the same
rule just before the probe, via UniquifyTargetForFreshRun. Resumable rows keep
their journal-recorded path untouched. DownloadRow.TargetPath needed a settable
accessor (init -> internal set).
VERIFY (passed live): exact original replay - 3 identical URLs, gate at 1:
targets solved at add time to f.bin / f (1).bin / f (2).bin, three separate
byte-exact 4194304 files, FINAL all Completed, suite 14/14. Launch-time layer -
crash-restored Paused row whose seeded target file was already occupied by an
unrelated 11-byte file, junk journal forcing the fresh reprobe path: idle
trigger fired once, the download landed as `2-qx (1).bin` byte-exact 4194304
and the foreign file was NOT overwritten; junk journal deleted by PrepareResume
and rebuilt cleanly by the fresh run. Test-harness gotcha banked: PowerShell's
`@($obj) | ConvertTo-Json` unwraps single-element arrays in the pipe - use
`ConvertTo-Json -InputObject @(...)` to preserve array semantics for the store
seed.

## M7d - proxy profile sets

OBSERVED (RE, 2026-10-22, HKCU\Software\DownloadManager on the local IDM 6.43.15
install): master integration switches `UseHttpProxy=0` / `UseFtpProxy=0` are
PLAIN numeric REG_DWORDs; subkeys `ProxyServers`, `ProxyPac`, `WBProxy` exist but
hold no values on this install (no named profiles have ever been configured
here), so external docs plus the UI-behavior model stand in for profile shape.
Captured per-job keys (e.g. `DownloadManager\2`) carry a per-download proxy
tracking value (`uBrProxy REG_SZ "4"`) alongside Host/Path/FileName/UA/Referer/
Cookie/EncPassword - i.e. the download JOB stores proxy-related state, suggesting
IDM resolves a proxy per job at start, keeping per-row behavior stable after the
fact even if the global default changes later.
INFERRED (own design; behavior only, no IDM code/strings): a named profile set
(Name, Type HTTP/SOCKS4/SOCKS4a/SOCKS5, Address/h, Port, Username, Password) with
a global default proxy chosen in Settings; a row binds its profile ONCE at
add-time, so later default changes or deletions never re-route a row mid-life
(mirrors the observed per-job stamping idea without any registry steps). SOCKS5
is the most-automatic type to support natively (dotnet runtime honors
`socks5://` WebProxy schemes); HTTP proxy covers 95% of real usage; socks4/socks4a
map to the runtime `socks4://` scheme (remote-DNS addendum of 4a not honored -
documented limitation).
PLAN: models first (`ProxyType`, `ProxyProfile`, `AppSettings.ProxyProfiles +
DefaultProxyProfile`, row stamp + persisted stamp), then a cached per-profile
HttpClient in the manager (BypassProxyOnLocal=false so localhost tests actually
route), Settings row-3 combo + Manage dialog (validated names/addr/port on OK),
and two wire-level E2Es backed by purpose-built harness modes: an HTTP
forward-proxy serving the payload file (only proxy listener alive; a successful
download therefore proves the proxy route), and a SOCKS5 TcpListener that logs
each `CONNECT host:port` then pipes the tunnel to the intentionally-targeted
harness server behind it (assert the CONNECT log + bytes).
VERIFY: both E2Es green - `p-e2e-http` (only http://127.0.0.1:32199 proxy listener
alive): `FINAL qx.bin=Completed`, file byte-exact 4194304 (SHA equal), proving the
HTTP route; `p-e2e-socks5` (proxy 32200 + serve 32192 behind the tunnel): FINAL
Completed byte-exact with the proxy report containing `socks5 CONNECT
localhost:32192`, proving the tunnel carried the download. Suite 14/14 both runs.
Two harness bugs were caught by the verification - first version echoed the SOCKS
greeting protocol wrongly (the VER byte was treated as the method count so the
proxy never sent `05 00` and the download sat in Probing forever), and the tunnel
was one-directional; both fixed and E2E now clean. Settings reset after the test
(profiles removed, `DefaultProxyProfile=""` otherwise ALL future downloads would
route via the dead proxy). Known v1 limitations: passwords stored as plaintext in
the settings.json body (never logged, never part of any report; future DPAPI);
socks4/4a remote-DNS unsupported; editing an existing profile rebuilds row stamps
only for FUTURE downloads (by design).

## M9 - saved site logins

OBSERVED (RE, 2026-10-22): the captured per-job key `HKCU\...\DownloadManager\2`
binds credentials to the JOB at add-time: `User REG_SZ "anonymous"` +
`EncPassword REG_NONE` (8-byte blob ending 0x00, some obfuscation — semantics
only, we do not copy the format) alongside the same pair for the origin URL
(`U0_u` / `U0_EncP`). The master `Passwords` subkey exists but holds no values on
this install (no logins saved here), so a saved-logins-list derives from typical
UI behavior, not registry evidence. Per-job stamping + one obfuscated blob per
store entry is the observed shape; the blob encoding stays theirs (clean-room).
INFERRED (own design): a flat saved-login list keyed by host (no port, no
wildcards v1) with user+password; rows authenticate via the standard credential
suite so Basic covers the common IDM-auth case and Digest/Negotiate come
naturally from the platform stack where offered. Password plaintext in
settings.json (consistent with proxy profiles v1) — documented limitation, DPAPI
future work. Save-login = an optional checkbox on the File Info dialog: explicit
per-add choice instead of a settings-only editor.
PLAN: models (`SavedLogin`, `AppSettings.SavedLogins`, row `AuthUser/AuthPass`
persisted), manager client cache keyed by (profile|user|pass), dialog Username/
Password fields + Save login (host-keyed upsert), Settings > Site logins manage
dialog (reuse of the ProxyProfilesDialog flush-on-selection pattern), dialog
probe uses a creded one-off client when fields hold data (otherwise the probe
never passes the server gate and auto-start never fires — a real wiring trap
caught during design), harness `--serve-user/--serve-pass` Basic gate.
VERIFY: three E2Es green — `manual`: `--smoke-auth e2e-user e2e-pass` traverses
the dialog path, probe passes, byte-exact 4194304 Completed with AuthUser/
AuthPass persisted; `saved`: preseeded `SavedLogins[localhost]` with no flags —
prefill supplied the credentials, same verified outcome; `negative`: no
credentials, server 401s the probe, NOTHING completes (evidence the gate is
real). One real bug: host matching initially included the port, so
`localhost:32193` never matched the stored `localhost` - match by bare host now.
Suite 14/14; settings/store reset after the runs.


## M10 - folder-tree categories / speed limiter / daily quotas
OBSERVED (RE, 2026-10-22, local IDM 6.43.15): category tree = one
`HKCU\...\DownloadManager\FoldersTree\<Name>` key per entry; values `ID` (REG_DWORD),
`mask` REG_SZ (space-separated extensions, e.g. Documents-style sets),
`pathW` REG_NONE - plain UTF-16LE bytes holding an absolute save path (NOT the
obfuscated blob format used elsewhere), plus `rememberLastPath`, `forSiteOnly`,
`sites` on site-bound entries. Built-ins present under FoldersTree mirror the
six default categories. No `Scheduler` subkey and no `OptionsSpeed` value
exists on this install, so IDM-side limiter/quota state offers no registry
evidence here; our limiter/quota behavior is derived from UI-level behavior
instead (own math, own persistence).
INFERRED (own design): user categories ride ON TOP of the fixed six, keyed by
name with extension masks; a rooted SaveDir overrides the default root
entirely, an empty one falls back to `<default dir>` (builtins map to
subfolders). One application-wide speed cap (KB/s, 0 = unlimited) shared by all
concurrent runs is the observable IDM model; a token bucket gives smooth
pacing without deadlocking a single large chunk. Daily quota is a bytes-per-day
counter with a day-roll reset; crossing the cap must stop NEW downloads
immediately and freeze in-flight ones at the crossing (not abandon them).
PLAN: `RateLimiter` (token bucket, capacity 1s, partial grants, 15 ms poll,
`SetLimit(0)` unlimited, shared instance = aggregate cap; lowered limits apply
mid-flight because the instance is reused, raised ones only to new runs);
`DownloadCategory.ResolveDir` + `CategoryTaxonomy.SetUserCategories` user layer
(`UserCategory` list in settings under `CategoryTree`); MainWindow left
`TreeView` (All downloads + categories) filtering an ICollectionView of rows;
Settings > Limits (SpeedBox KB/s, QuotaBox MB/day); manage-categories dialog
(builtins read-only, user add/delete, duplicate/builtin-name validation);
`DownloadManager` quota machinery - `EnsureQuotaDay` (stamp reset),
`QuotaReached`, `Pump` gate (queued rows stay Queued), `RegisterQuotaBytes` on
completion (counts TotalSize; pauses Running rows when crossed) with IMMEDIATE
settings.json persistence via a save hook for kill-safety; harness parity via
file + store-state evidence.
VERIFY: three E2Es green - `speed`: preseeded 64 KB/s, 1 MiB via harness serve
completed at 18.0 s (bounded asserts 10-30 s), hash-equal, State=3; `quota`:
preseeded BytesToday=3,000,000, cap=4,194,304, two 2 MiB adds -> a.bin
Completed byte-exact and BytesToday=5,097,152 PERSISTED in settings.json
despite the hard kill (the persistence hook was added BECAUSE the first run
showed the day reset to graceful-exit-only saving - a real data-loss bug on
crash), b.bin never started (State=6); `cat`: user category ReaX (ext xyz,
rooted dir) routed the .xyz add byte-exact into the rooted dir with
cat-report line `ReaX|<dir>` and store Category=ReaX. Two more real bugs fixed:
fresh-run probe failures left rows stuck in Probing forever (launcher now
catches probe exceptions as row Error state - unknown to occur in pre-E2E runs
because the smoke harness previously never produced probe-negative paths);
smoke URLs used a serve path outside the harness `/download/` prefix and the
resulting 404 was the probe stall's cause. Suite 17/17 (new: RateLimiter
unlimited-immediate, 512 KiB @ 128 KiB/s within 3-15 s, SetLimit(0) releases);
runtime reset afterwards.




## M11 - scheduler after-action / batch wizard (chunk 12: 2026-10-22)
OBSERVED (behavioral, local IDM 6.43 technical reference - no code/assets examined this round): the local install demonstrably resolves the scheduler's after-completion action from in-app settings - when a scheduled queue drains, the app continues running with the completed list in view (a do-nothing path exists), and an option exists for the application to terminate itself once the scheduler-triggered work finishes once. The Queue/Scheduler registry subtrees stay empty across these actions on this box, so mapping remains purely in-app state (consistent with the M6/M7 findings: export/import is a user feature, runtime behavior is store-driven). On the batch side, behavior is defined by the documented feature surface (Add batch download): a url template with a literal * where the number range belongs, numeric from..to bounds, digit padding, a preview list, and intake from the clipboard and text files, enqueued as one batch.
INFERRED (own design): the after-action must be anchored to the scheduler itself, not to the download list: a plain list full of Completed rows from manual adds must never terminate the app. Only a scheduler trigger that actually started work arms the exit decision, and it fires when the afternoon observation tick sees all rows Completed. Batch intake funnels every accession (wizard commit, clipboard import, file import) through the same AddFromUrlAsync path the Add URL button uses, so category routing, target planning and the concurrency gate behave identically; the wizard expands the template by replacing the first * with the range number (optionally zero-padded) and validates each expanded line as an http(s) or ftp URL before offering it.
PLAN: settings field ScheduleAfterAction (none|exit), applied from Settings > Scheduler (combo When scheduler downloads are done: Do nothing / Exit Gannet); MainWindow _afterActionEligible armed in TriggerSchedule and consumed in the OnScheduleTick all-Completed branch, appending AFTER_ACTION=exit to the smoke schedule report and issuing a graceful Close() for the window (through OnClosing's normal save path). BatchWizardDialog with template/range/pad inputs, live preview with count and validation, clipboard and text-file import buttons appending to the extra-URLs box; Tasks menu (Add batch download Ctrl+Shift+B wired via PreviewKeyDown, Import from clipboard, Import from text file); App smoke flags --smoke-batch-template/-template-from/-template-to/-pad (pre-filled dialog with a 1.5 s self-commit reproducing press-Add-all exactly) and --smoke-import-file (scripted walk of the real import path without the file picker). E2E gannet-sched-batch-e2e.ps1 modes batch-template (port 32410), batch-import (32411), sched-after (paired ports 32412/32413), all asserting on the on-disk store States and served-payload byte equality.
VERIFY: three E2Es green - batch-template: wizard smoke self-committed 3 rows from f*.bin (1..3), f1/f2/f3.bin all State=3 byte-equal to the served payload; batch-import: a list containing one junk line + 2 valid URLs produced exactly two rows (junk filtered by the http(s)/ftp pre-filter), one.bin/two.bin State=3 byte-equal; sched-after: two seeded Paused rows with junk journals were restored, the idle trigger fired at the 4 s override (TRIGGER idle rows=2), both rows reached State=3 byte-exact, the report shows FINAL rows=2 plus AFTER_ACTION=exit and the shell exited itself (elapsed 11 s, waited as an un-killed pass-through process). One harness-side test defect fixed during the run: the exit-watcher grabbed the shell by name and returned null if it checked too early, immediately reporting a false exit - fixed by launching with -PassThru and refreshing the exact process object. Suite 17/17 re-run after the settings field landed; runtime reset afterwards.

## M12 - task table / context menu / column layout

OBSERVED (owner UI-surface table, artifact ids D102/D209/M129/D487/D505/D506 do not exist in our docs; treated as the OBSERVED contract of record):
  - task table: queue marker, file name, size, progress, speed, time remaining, rate overlap, description; sorting on every column, multi-selection, keyboard nav, resizable column widths.
  - additional columns submenu: last attempt, save path, referrer, parent page; show/hide/reorder.
  - task context menu: redownload, properties (URL + description), refresh download address, columns submenu.
  - no copies of IDM assets/strings; our naming/id scheme (queue/file/size/progress/speed/left/cat/conns/desc/status + lastatt/savepath/referrer/parent) is own design.

INFERRED:
  - Sorting restores a view order and a hidden set per table; refresh of widths persists live (operator drag persists immediately).
  - Redownload on a RUNNING row cancels it first (terminal→queue rule); the cancel-then-queue is the same machine state the busy-flag uses.
  - Properties dialog folds "refresh address" into the URL field (our convergence with the separately observed IDM menu item).
  - Junk target hypothesis: a completed row whose target got externally corrupted (size != entry) must be overwritable WITHOUT renames - the fresh-use rename guard only protects ADD flows, not released must-rewrite rows.

PLAN (independent design):
  - GridView built in code from a column spec array; `MainWindow.ColumnId` attached property identifiers each column; table layout state (order/hidden/widths) lives in settings.json's TableLayout.
  - OnColumnHeaderClick toggles the multi-run mapper and CustomSort (Comparer<DownloadRow>.Create inside a TableSortComparer facade).
  - New download table row descriptions arrive via DataTable column offsets; the DownloadRow display props compute derived strings (QueueText/TimeLeftText/DescriptionText/SavePathText/ReferrerText/ParentText/LastAttemptText/Remaining; _rateBytesPerSec + UpdateRate()).
  - RedownloadRow: cancel path for active rows; terminal rows reload fresh (delete journal + NeedsFreshProbe=true + ForceOverwrite one-shot so UniquifyTargetForFreshRun does NOT rename the redownload target).
  - OnLoaded restore gains Description/Referrer/ParentUrl/LastAttemptUtc mapping; PersistedDownload grows those fields.

VERIFY (e2e gannet-table-e2e.ps1):
  - mode layout: colorder+toggle+sort+width smoke report SORT/VIEW/HIDDEN/TOGGLE/SETW/ROW0/ROW1/W + settings.json `"file": 333` all PASS.
  - mode redown: 32768-byte payload A; junk the target with 49152 bytes; --smoke-redownload rdsmall.bin re-probes; PASS_TRUNCATE final=32768 hash-eQUAL payload A (fresh-run rename avoided via ForceOverwrite; old junk got truncated).
  - mode props: --smoke-prop-desc gd_small.bin:smoke-desc updates the store description and report PROP line PASS.
  - suite 17/17 PASS after all the table changes.

## M13 - tray + drop target

OBSERVED (behavioral, local IDM 6.43 technical reference - no code/assets examined this round): the local install coexists as a small notification-area presence while its main window is closed, offering from the tray a way to bring the app back and a disposition for the close action, and it hosts a free-floating drop basket that accepts dragged links/files even with the main window hidden; the downloaded intake of the basket is the same File Info dialog and manager as a normal add.

INFERRED (own design):
  - Tray icon and close-to-tray are two independent features: the icon is drawn at runtime (dark disc + green down arrow + grey tray line, no asset shipped); the WPF app survives while its main window is hidden because Close() is intercepted, not because of a special window.
  - The basket must not have its own intake logic - drags land in the SAME OfferDroppedData pipeline as main-window drops, so all collision/category/login rules apply unchanged.
  - The tray menu (Open / Drop target / Close to tray / Quit) mirrors the toolbar Drop toggle: one source of truth in settings.json (DropTargetVisible, CloseToTray).

PLAN: TrayIconService (P/Invoke Shell_NotifyIcon over a message-only HwndSource; 32bpp ICO bytes built in memory bottom-up + CreateIconFromResourceEx so WinForms never enters the project; floating WPF ContextMenu on WM_CONTEXTMENU/WM_RBUTTONUP, WM_LBUTTONDBLCLK reopens the window). DropTargetWindow 120x120 borderless topmost; MainWindow.ToggleDropTarget flips both the tray check and DropButton; OnClosing branches close-to-tray (hide) vs real close (pause running rows, dispose tray + basket, persist). Smoke: --smoke-tray [report] (+--smoke-tray-close simulating the real menu-toggle path) and --smoke-drop-target report --smoke-drop-target-url url.

VERIFY (e2e gannet-tray-e2e.ps1):
  - mode tray: report TRAY=True and after Close() CLOSE_ISVISIBLE=False + HIDDEN_TO_TRAY=True + C2T_after=True, settings.json "CloseToTray": true, app alive while hidden - 13/13 PASS.
  - mode drop: harness payload 33792 bytes on 32415; basket visible; SimulateDrop sfida-commits the File Info dialog (probe passes; row added; State=3 Completed); saved file byte-equal at the preseeded DefaultDirectory; settings.json "DropTargetVisible": true - 10/10 PASS.
  - Two e2e-side defects fixed while wiring: the drop URL must ride --smoke-drop-target-url (positional args after the report are ignored by the flag parser, which made the dialog probe a dead port and stall), and the preseeded save dir must use the AppSettings key DefaultDirectory (the earlier DefaultSavePath key was silently dropped and files landed in %USERPROFILE%\Downloads).
  - Suite 17/17 re-run after the tray service landed; runtime reset afterwards.


## M14 - named queues + queue context menu

OBSERVED (owner UI-surface table, artifact ids M208/D51x do not exist in our docs; treated as the OBSERVED contract of record): the task table exposes a queue marker column, and a task context menu lets the operator pick a specific queue to move selections to plus queue-wide pause/resume acts. Our queue column spec was id "queue", header "Q", width 48, bound to QueueText, which previously rendered "Q1" while queued and "" otherwise; the sort case for "queue" compares QueueText textually.

INFERRED (own design):
  - A named queue is a lane label carried by each row, not a separate scheduler: every row belongs to exactly one lane ("General" default), the column shows that name permanently (an inversion of the Q1-while-queued marker), and moving a row changes ONLY the label - download state machine untouched.
  - Queue-wide acts act on lane membership: pause parks running rows via the normal pause request and pulls queued rows out of the pump gate immediately; resume re-enters every paused/cancelled/errored row of the lane exactly like an individual Resume. The concurrency gate (MaxConcurrentDownloads) can make one row Running and a lane-mate permanently Queued, which makes PAUSE_QUEUED deterministic in tests.
  - User-created lane names persist in settings.json NamedQueues; "General" stays implicit and always offered; the set of known lanes is settings names row queues ever used (union), so a deleted settings entry never hides an active lane.
  - Junk-journal trap: the raw Enqueue path does NOT qualify journals (Pump chooses LaunchJournal when NeedsFreshProbe is false) - a restored row with a junk journal instant-errors; only Resume goes through PrepareResume, which deletes the junk and fresh-probes. Smoke walks must drive the Resume path, the same lesson the M11 scheduler-after-action chunk hit through EnqueueForSchedule.

PLAN (implemented):
  - DownloadRow gains Queue (default "General") and QueueText => Queue plus RaiseQueueChanged; PersistedDownload gains Queue and DownloadStore.Save persists it; OnLoaded maps empty/missing to "General". AppSettings gains NamedQueues: List<string>.
  - DownloadManager gains SetQueue(rows, queue) (label change + persist), PauseQueue(queue) -> (running, queued) counts, ResumeQueue(queue) -> resumed count; MainWindow queue column becomes ("queue", "Queue", 110).
  - Row context menu gains a _Queue submenu built on every open (UpdateQueueMenu from KnownQueues): checkable lane names wired to OnQueueMove (EnsureQueue + SetQueue over the real selection), _New queue... opens the own QueueNameDialog (tiny input dialog, OK/Enter/Cancel), and when the selection shares exactly one lane, _Pause queue/_Res_ume queue act over that lane name.
  - Smoke: --smoke-queues-report <file> [--smoke-queues-name smokeQ]; AutoSmokeQueues walks: EnsureQueue + SetQueue all rows (MOVED/QROWALL/STORE_Q/STATE_START written at once), Resume both rows, +2.5s PauseQueue (PAUSE_RUNNING/PAUSE_QUEUED/STATE_PAUSEQ), +2.5s ResumeQueue (RESUMED), +30s finals (STATE_FINAL/ERR/FILE_ALL/STORE_FINAL/MENU).

VERIFY (e2e gannet-queues-e2e.ps1, harness 4 MiB payload + --delay-ms 80 on port 32416, two junk-journal paused rows a.bin/b.bin, MaxConcurrentDownloads=1):
  - MOVED=2, QROWALL=smokeQ|smokeQ, STORE_Q=smokeQ|smokeQ (downloads.json carries the lane), STATE_START=2|2, PAUSE_RUNNING=1 + PAUSE_QUEUED=1 + STATE_PAUSEQ=1|2, RESUMED=2, STATE_FINAL=3|3, FILE_ALL=True|True, STORE_FINAL=smokeQ:3|smokeQ:3, MENU=General|smokeQ, settings.json NamedQueues contains smokeQ, both targets byte-size-equal the payload - 15/15 PASS.
  - Three e2e-side defects fixed while wiring: the first walk used raw Enqueue and both rows instant-errored on their junk journals (STATE_PAUSEQ=5|5; switched to the Resume path which qualifies journals); the settings NamedQueues assertion first expected "General" inside the array although General stays implicit; the final tick needed a 30s window because both re-run rows finish lane-sequentially (row0 ~+10s, row1 ~+16s).
  - Suite 17/17 re-run after the model/manager/UI changes; runtime reset afterwards.


## M15 - search bar

OBSERVED (owner UI-surface table, artifact id M207 does not exist in our docs; treated as the OBSERVED contract of record): the main window offers a search field for the task list that narrows the visible downloads while the filter is engaged.

INFERRED (own design):
  - Search composes WITH the existing category tree filter (AND), replacing neither: `_view.Refresh()` re-evaluates one FilterRows predicate covering both conditions.
  - The match surface covers the row's identity fields (file name, URL, description, category, queue lane) via one case-insensitive substring - one box, no advanced syntax (independent design).
  - Esc in the box clears it and returns focus to the table flow; the empty term is a no-op filter.

PLAN (implemented): a 220px SearchBox TextBox on the toolbar (OnSearchChanged > _searchText.Trim() > _view.Refresh(); OnSearchKeyDown clears on Escape; MatchesSearch concatenates FileNameText/Url/Description/Category/Queue). Smoke: --smoke-search-report <file> --smoke-search-text <term>; AutoSmokeSearch drives the real TextChanged path for one term (VISIBLE/WHO lines), then clears via SearchBox.Text = "" and reports VISIBLE_CLEAR/WHO_CLEAR.

VERIFY (e2e gannet-search-e2e.ps1, three junk-journal paused rows alpha/bravo/charlie, charlie carrying Queue=smokeQ + description "smoky smoke page"):
  - term br: VISIBLE=1 + WHO=bravo.bin (file name match), clear: VISIBLE_CLEAR=3 with all three rows - PASS.
  - term smoky: VISIBLE=1 + WHO=charlie.bin (description-only match; queue in the haystack too), clear restores all - PASS.
  - Note: terms are single tokens in Start-Process ArgumentList (PS joins array elements with spaces and never quotes them; space-bearing values must be embedded with explicit quotes or reach the app split - proven by the appearance font bug below).
  - Suite 17/17 after the changes.

## M16 - appearance dialog

OBSERVED (owner UI-surface table, artifact id M130 does not exist in our docs; treated as the OBSERVED contract of record): the app carries an appearance/preferences dialog exposing a font family, a font size and a color scheme choice for the download list surfaces.

INFERRED (own design):
  - Appearance scope is deliberately narrow: font family + size land on the task table, and a dark/light scheme swaps the five named chrome surfaces (window, menu, category tree, task table, status line). Body XAML keeps its hardcoded dark hexes as the defaults; only these surfaces swap at runtime through ApplyAppearance() - no global brush-resource refactor for this chunk.
  - Dialog-to-settings mapping lives in ONE method, Commit(AppSettings), so the smoke hook can drive the exact OK path headlessly (a window object without ShowDialog).
  - Defaults live in AppSettings initializers: AppearanceFontFamily "Segoe UI", AppearanceFontSize 0 (=12 at apply time), AppearanceTheme "dark".

PLAN (implemented): File>_Appearance... opens AppearanceDialog (family ComboBox [Segoe UI/Consolas/Courier New/Arial], size TextBox 8..32, theme ComboBox [dark/light]); OK persists via Commit + _settings.Save() + ApplyAppearance(); OnLoaded applies saved appearance before FirstRunSetup. Smoke: --smoke-appearance-report <file> [--smoke-appearance-font --smoke-appearance-size --smoke-appearance-theme]; the hook SmokeFill()s the dialog fields, Calls Commit+Save+Apply and reports FONT/SIZE/THEME/WINBG/LISTBG/STATUSFG (color hex strings).

VERIFY (e2e gannet-mean-e2e.ps1, two runs):
  - dark defaults: FONT=Segoe UI, SIZE=12, WINBG=#FF0D1117, LISTBG=#FF161B22, STATUSFG=#FF8B949E, settings.json persisted - PASS.
  - light + Courier New 14: FONT=Courier New, SIZE=14, WINBG=#FFFAFBFC, LISTBG=#FFEAEEF2, STATUSFG=#FF57606A, persisted `"AppearanceTheme": "light"` + `"AppearanceFontSize": 14` - 12/12 PASS.
  - One e2e-side defect fixed while wiring: Start-Process -ArgumentList does NOT quote array elements - "Courier New" arrived as two argv tokens and the flag parser consumed only "Courier" (argLen=7 debug proved it); values with spaces must be embedded with explicit `"Courier New"` quotes in the element. The combo TryPick fallback (SelectedIndex=0) masked the mismatch as "attempted Segoe UI" until the arg-length debug line isolated the harness.
  - Suite 17/17 re-run after all appearance changes; runtime reset afterwards.

## M17 — Add-dialog completion: URL history, Add Later, queue selector (clean-room)

### OBSERVED (confirming evidence-derived claims; no native assets reused)
- Reference notes rows 1/2/4: manual add dialog closes in three ways - "Start" launches immediately, "Add Later" joins the queue without starting, "Cancel" discards. The URL field is an editable combo holding prior URLs; a "Queue:" field lets the task pick its lane at add time.
- Retrofit evidence: reading through the reference table image the user pasted (19 capability rows); rows 6/8/9/11/12/14 verified complete; remaining: eager pre-transfer, per-connection details, timestamps, ZIP preview, delete semantics, completion actions, URL history.

### INFERRED
- URL history = most-recent-first insert, case-insensitive dedupe, bounded list (20). The combo items are advisory only; the dialog still validates the raw typed URL.
- "Add Later" rows must join the lane queue WITHOUT opening the limiter now; they start when the queue pumps (another download completes / lane or row start). A deferred row that sits already inside the pump queue needs a row-level "start now" that jumps to front + Pump, not an Enqueue early-return swallow.
- Deferred add needs its own engine path: `EnqueueDeferred` (queue membership + Queued state + persist, NO Pump call) distinct from `Enqueue`.

### PLAN
- AppSettings.`UrlHistory: List<string>` cap 20 on commit; `FileInfoDialog` URL TextBox -> editable ComboBox fed from history; buttons "Add Later" before Start; new "Queue:" combo listing General + NamedQueues (preset lane appended + selected for smoke).
- `DownloadManager`: `AddPendingRow` gains `queue` param -> row.Queue; `AddFromUrlAsync(queue)`; new `AddFromUrlDeferredAsync` + `EnqueueDeferred` (no Pump). `Resume(row)` extended: Queued-state rows now jump front + Pump (start-now; also the missing Start-Now for preexisting queued rows).
- `MainWindow.RunFileInfoResult(result, startNow)`: CommitUrlHistory (dedupe, insert-0, cap), `EnsureQueue(result.Queue)`, deferred vs immediate add call. `CommitUrlHistory` helper private; `_settings.Save()` on commit.
- Smoke: `AutoSmokeAddDialog(report,url,mode,queue)` + flags `--smoke-add-report/url/mode/queue`: dialog auto-closes on probe (Start-now or Later per smokeMode deferred by ctor), reads last row state; later-mode asserts Queued(6) then drives `_manager.Resume(row)` (the user path); polls max 60 s for completion; reports URL/STATE_ADD/LATER_OK/STATE_FINAL/ERR/FILE_ALL/STORE_Q/URLHIST/HIST0.
- E2E `gannet-add-e2e.ps1` (port 32418, 256 KiB payload, no delay; ONE runtime reused across 3 runs so settings history accumulates): run1 Start URLHIST=1; run2 Later (LATER_OK + STATE_ADD=6 unpumped, then completes); run3 Start + queue smokeQ (STORE_Q=smokeQ); settings asserts: UrlHistory count=3 exact order [run3, run2, run1], NamedQueues has smokeQ.

### VERIFY (18/18 asserts, 2020-10-22 session)
- e2e ALL PASS: rep1 STATE_ADD=0..STATE_FINAL=3 FILE_ALL True URLHIST=1 HIST0=addhist1.bin STORE_Q=General; rep2 STATE_ADD=6 LATER_OK=True STATE_FINAL=3 URLHIST=2 HIST0=addlate2.bin; rep3 STORE_Q=smokeQ URLHIST=3 HIST0=addqueue3.bin; settings UrlHistory 3 in order + smokeQ lane.
- Defects caught en route:
  1) Script-side: Wait-Report positional mixup (needle='60'') + phase-1 kill before STATE_FINAL -> both fixed (poll for 'STATE_FINAL' substring).
  2) Engine defect (was a real code bug, not a smoke artificer): deferred row joined `_queue`, then smoke's row `Resume(row)` was an early-return swallow (`Row already in _queue`). Resume(row) now handles DownloadState.Queued with front-jump + Pump. Run 2 completed in full after that fix.
- Build 0 errors 0 warnings. Suite 17/17 (32 s).

Todo list screen replacement—visit the blades: next chunk M18 delete semantics + completion actions (rows 7 + 10).
## M18 - Delete semantics + completion actions (clean-room)

### OBSERVED (evidence-derived; no native assets)
- Rows 7 + 10 of the reference table: task removal is distinct from removal with file deletion; delete-from-disk is guarded by a confirmation; per-task completion can auto-open the file or its containing folder; after-all-done program actions (exit) already existed for the scheduler (M11) and stay scheduler-scoped.

### INFERRED
- Two-tier remove UX: plain Remove (task only, never prompts) vs "Delete File" (Yes = delete completed files from disk + remove tasks; No = remove tasks only; Cancel). Prompt controlled by settings "Ask for confirmation when deleting files from disk" (default on).
- Completion action fires ONCE per row on the Completed edge (1 s refresh tick edge-detect via a seen-set); "none" default; open-file shells the target, open-folder shells the directory.
- Test seam: the opener is suppressible (OpenCompletedHook) so E2E can prove the action fired without actually spawning explorer on a .bin.

### PLAN
- AppSettings: CompletedFileAction ("none"|"open-file"|"open-folder"), ConfirmDeleteFiles (true).
- SettingsDialog: "When a download finishes:" combo + confirm-delete checkbox; mapped via Tag, preloaded in ctor; saved in OnSettings alongside ScheduleAfterAction.
- MainWindow row context menu: "_Delete File" (Shift+Del) after Remove; handler OnDeleteFileFromDisk (prompt Yes/No/Cancel per INFERRED; eligible = Completed rows whose file exists; File.Delete failures surface in StatusLine; all selected rows then RemoveAt).
- MainWindow OnRefreshTick: _completedSeen HashSet edge; InvokeCompletedAction honors the setting; OpenCompletedHook internal seam records instead of shelling.
- Smoke: AutoSmokeDeleteOpen(report,url,mode) + flags --smoke-del-report/url/mode: sets CompletedFileAction=mode + ConfirmDeleteFiles=false (prompt path documented manual), adds a real row via AddFromUrlAsync, waits for Completed (1 s ticks, cap 45), reports MODE/STATE_FINAL/OPENED/DIR, selects the row and drives the REAL OnDeleteFileFromDisk, then reports DEL_FILE_GONE/ROWS_REMAIN/STORE_ROWS.
- E2E gannet-del-e2e.ps1 (port 32419, 256 KiB payload, shared runtime): run1 open-file (OPENED must equal DIR\file), run2 open-folder (OPENED must equal DIR exactly), run3 none (OPENED=none); every run asserts file deleted + rows/store emptied; final settings.json asserts both keys persisted.

### VERIFY (19/19 asserts, 2026-10-22)
- e2e ALL PASS. Rows land in the real default Downloads dir; each run: STATE_FINAL=3, action recorder exact, DEL_FILE_GONE=True, ROWS_REMAIN=0, STORE_ROWS=0. Settings: CompletedFileAction persisted (run3 "none" last), ConfirmDeleteFiles=false (set by the helper).
- Build 0 errors. Suite 17/17 (35 s). Manual note: the Yes/No/Cancel prompt with ConfirmDeleteFiles=true is exercised by hand (modal cannot be auto-clicked); the code path is identical up to the MessageBox branch.
- Next chunk: M19 small-cluster (clipboard export, sounds, antivirus hook, timestamps - rows 15/17/18/16).
## M19 - Small cluster: export URL list, completion sound, AV hook, server timestamps

### OBSERVED (evidence-derived; no native assets)
- Row 15 of the reference table: export task URLs to a text file; scopes follow the table selection (all / selected / queued). Row 18: optional completion sound. Row 17: external antivirus executable runs on completed files. Row 16: option to stamp the finished file's modified time from the server.

### INFERRED
- Export: Tasks menu "Export URL list..." -> scope dialog (All/Selected/Queued radios) -> SaveFileDialog; one URL per line.
- Queued scope = DownloadState.Queued only. Restored non-completed rows load as Paused, so the honest queued fixture is a live Add Later (deferred) row.
- Extras fire on the same once-per-row completion edge as M18: HEAD Last-Modified stamp -> AV command -> sound -> CompletedFileAction. All failures are silent (offline / auth-gated hosts simply keep the download time).
- AV: AvCommand + AvParameters, {file} expands to the quoted target, hidden detached process (UseShellExecute=false, CreateNoWindow=true).
- Seams: PlaySoundHook records instead of playing; _smokeStampedUtc / _smokeAvRan record outcomes.

### PLAN
- AppSettings: PlayCompletionSound, ApplyServerTimestamp, AvEnabled, AvCommand, AvParameters (default "{file}").
- SettingsDialog: "Files and events" GroupBox at row 6 (sound/stamp/AV checkboxes + command/params boxes), OK row -> 7, Height 580->680; preload in ctor, save in OnSettings.
- ExportScopeDialog (new): All/Selected/Queued radios, Scope property. MainWindow OnExportFile + internal RunExport(scope,path) writing row.Url lines (all/queued/selected).
- InvokeCompletedAction: stamp (HEAD via _manager.Http, Content.Headers.LastModified -> File.SetLastWriteTimeUtc) -> RunAvScan -> sound (SystemSounds.Asterisk.Play behind hook) -> M18 switch.
- Smoke: AutoSmokeExport(report,path,deferredUrl) creates a real deferred row, then exports all/queued/selected reporting ROWS/EXPORT_*/URL lists; AutoSmokeFinishers(report,url,proof) enables all three extras (cmd.exe /c echo {file} > proof), waits for Completed plus extra ticks for the async HEAD, reports STATE_FINAL/STAMPED/SOUND/AV_RAN/AV_PROOF. Flags: --smoke-export-report/path/url, --smoke-finishers-report/url/proof.
- Harness: fixed Last-Modified "Wed, 21 Oct 2026 12:00:00 GMT" on download responses (HEAD + GET).
- E2E gannet-cluster-e2e.ps1 (port 32420): run1 preseeded 2 completed rows (junk journals required by restore) + real deferred row; run2 finishers; final settings.json asserts all five keys.

### VERIFY (18/18 asserts, 2026-10-23)
- e2e ALL PASS: run1 ROWS=3, EXPORT_ALL=3 (a|b|deferred), EXPORT_QUEUED=1 (=deferred), EXPORT_SELECTED=1 (=first row) and the on-disk file exact; run2 STATE_FINAL=3, STAMPED=2026-10-21T12:00:00.0000000Z, SOUND=True, AV_RAN=True, AV_PROOF contains the target; 5 settings keys persisted.
- Corrections en route:
  1) Preseeded State=6 loads as Paused (restore maps any non-Completed state to Paused) and rows without a journal file are skipped - fixture switched to a real AddFromUrlDeferredAsync row plus junk journals.
  2) Script assert bug: Get-Content on a 1-line file returns a scalar string, and [0] indexes a char - wrapped in @().
- Build 0 errors. Suite 17/17 (38 s).
- Next chunk: M20 eager pre-transfer (CONNECT at transfer start), then M21 per-connection details, M22 ZIP preview.
## M20 - Eager pre-transfer while the File Info dialog is open

Status: CLOSED (e2e gannet-eager-e2e.ps1, 19/19 asserts, port 32421; suite 17/17)

- OBSERVED (spec docs/01-idm-parity-spec.md line 105): the reference starts the
  download while the Download File Info dialog is still open ("Start download
  immediately while showing Download File Info", default ON), so bytes
  accumulate before the operator presses Start. Initial evidence came from the
  spec pointer; the actual behavior was verified through our own runs below.
- INFERRED: Start must not re-add a second transfer when the dialog already
  began one; confirming the dialog adopts the in-flight row. Editing the URL,
  destination, file name or credentials mid-flight cannot re-point a running
  transfer, so the provisional one is discarded and a fresh add starts. Cancel
  must remove the provisional row together with its journal and partial file.
- PLAN: AppSettings.StartImmediatelyWhileInfo (default true) + Settings
  checkbox in the Files-and-events group; FileInfoDialog composes a provisional
  Result on probe success and calls an owner-supplied EagerStartHook; the owner
  (MainWindow) starts a real DownloadManager row in the General lane. On close
  the dialog snapshots the provisional fields and bytes downloaded; Start
  adopts the row when URL/save dir/name/auth are unchanged
  (DownloadManager.AdoptEagerRow folds description/category/queue into the live
  row), everything else discards. Discard pauses a Running row, waits for the
  writer to settle (bounded, also covers Probing), removes the row, then deletes
  the partial file and journal. Add Later keeps the V1 simplification: the
  eager transfer is discarded and the normal deferred add is created.
- VERIFY: run 1 (8 MiB payload, 100 ms per 64 KiB chunk, 1.2 s hold) reported
  EAGER_STARTED=True, BYTES_BEFORE_CLOSE=5767168 (bytes accumulated while the
  dialog was open, strictly below the 8388608-byte final size), one row at
  Completed with the exact payload size, and one persisted store row. Run 2
  (Cancel at 700 ms, 3538944 bytes in) reported no rows, an empty store and no
  leftover partial file. Run 3 (destination edited to a moved directory)
  discarded the provisional transfer in the default dir, completed 8 MiB under
  the moved dir, and left no stray partial behind. The M17 add-dialog e2e was
  re-run as regression (18/18): its smoke pins StartImmediatelyWhileInfo off
  because its assertions describe the deferred-vs-started add path only.
- NOTE: an adopted eager row keeps its initial target resolution (add-time
  uniquify) even if the dialog's composed path was re-uniquified at Start; the
  adoption comparison therefore keys on URL + directory + file name, not the
  resolved target path.

## M21 - Per-connection details dialog

Status: CLOSED (e2e gannet-conn-e2e.ps1, 12/12 asserts, port 32422; suite 17/17)

- OBSERVED (row 13 of the reference capability table): the download can be
  inspected per connection, i.e. the progress view breaks the transfer down by
  the parallel connections' current work (each connection's assigned range and
  progress), not just one aggregate bar.
- INFERRED: one dialog per task, opened from the row context menu, showing each
  engine segment with the worker (connection) serving it, its byte range,
  downloaded/remaining and state; live while the transfer runs; empty for tasks
  without an active engine instance (queued/finished/failed rows).
- PLAN: Core `ConnectionSnapshot` (Connection = owner worker, Segment index,
  Start/End, Downloaded, Status) and `SegmentedDownloader.SnapshotConnections()`
  taking the engine's segment lock and ordering running -> pending -> done;
  `DownloadRow.ActiveDownloader` set in StartRunAsync and cleared only by the
  run that owns it (generation-safe); `DownloadManager.SnapshotConnections(row)`
  returns an empty list without a live engine. New `ConnectionsDialog` (700x430)
  with a read-only DataGrid (Connection/Segment/Range/Downloaded/Remaining/
  Status), title and header carrying the file name and active/total counts, a
  500 ms DispatcherTimer refresh, stopped on close. Row context menu gains
  "_Connections..." after Properties; handler shows the dialog centered on the
  owner.
- VERIFY: a live 8 MiB / 8-connection / 100 ms-per-chunk run reported
  SNAP_STATE=Running, CONNS_ACTIVE=8, SEGMENTS_TOTAL=8, OWNERS=8 distinct
  workers, SUM_D1=2097152 after the claim delay, SUM_D2=7798784 1.2 s later
  (live growth), DIALOG_ROWS=8 with header "conn.bin - 8 active connection(s),
  8 segment(s)" and first row "Conn 1 | Seg 1 | downloading"; the transfer then
  completed at the exact 8388608-byte payload size. M20 eager e2e re-run as
  regression (19/19) since the row menu and shell changed; suite 17/17.
- NOTE: segments can outnumber workers after dynamic splits (a finished worker
  may own multiple completed segments), so the dialog labels rows by
  Connection+Segment rather than assuming a 1:1 map; the reference's aggregate
  connection count remains the row-level ConnectionsText.

## M22 - ZIP preview

Status: CLOSED (e2e gannet-zip-e2e.ps1, 15/15 asserts, port 32423; suite 17/17)

- OBSERVED (row 14 of the reference capability table): archives can be inspected
  before downloading - a preview lists the ZIP's contents without pulling the
  payload (the reference offers this for ZIP-like types).
- INFERRED: the preview must not spend download bandwidth on file data; read the
  archive's central directory only. It needs a resumable (Range-capable) URL,
  since the directory and end record live at the archive's tail; non-zip names
  or servers without Range get no preview offer. The entry list is a read-only
  inventory (name, unpacked/packed size, modified time), not an extractor.
- PLAN: Core `ZipPreview.FetchAsync(http, url, totalSize)` - bounded tail read
  (last 64 KiB + max comment), backward EOCD scan, ZIP64 EOCD-locator fallback,
  central-directory Range fetch capped at 8 MiB, entry parse capped at 5000
  names (UTF-8; legacy CP437 best-effort). File Info dialog gains a `_Preview`
  button, enabled only when the probe landed with `AcceptRanges` and the derived
  name ends in a ZIP-like extension (.zip/.jar/.docx/.xlsx/.pptx/.odt/.ods/
  .apk/.epub/.xpi); a URL change clears the previous probe and re-gates it.
  New `ZipPreviewDialog` (720x460 DataGrid Name/Size/Packed/Modified) states
  that only the central directory was read. Failures surface in the probe text
  tooltip, never as a modal.
- VERIFY: a real 336-byte ZIP (alpha/beta/gamma.txt) served over HTTP previewed
  as PREVIEW_AVAILABLE=True, ENTRIES=3, NAMES=alpha.txt|beta.txt|gamma.txt,
  FIRST=alpha.txt, FIRST_SIZE=5, DIR_BYTES=164 - with ROWS=0 and an untouched
  save directory (nothing downloaded). The same bytes under a .bin URL were
  refused as `not-zip-like` with no row. M17 add-dialog 18/18 and M20 eager
  19/19 re-ran green (File Info dialog changed); suite 17/17.
- NOTE: the smoke path parses the same central directory but skips showing the
  entry dialog, then closes as Cancel, so a preview can never create a download
  row; entry order follows the archive's central directory.

## M23 - Download this video/music or both (browser panel)

Status: CLOSED (e2e gannet-media-e2e.ps1, 26/26 asserts, ports 32424/32425; suite
17/17; M17/M20/M21/M22 re-ran green; Playwright panel check passed)

- OBSERVED (row 20 of the reference capability table; reference build
  idman643build15): on a page carrying media the browser surfaces a small
  floating panel offering the page's video and/or music, with the transfer done
  by the native downloader. Reverse-engineering the shipped extension packages
  (Edge CRX + Firefox XPI) showed the panel is NOT part of the extension: the
  content script only detects media candidates (`<video>/<audio>`, sources,
  `og:video`/`og:audio`, stream meta, media links) and posts numeric messages to
  the native side; the panel itself is rendered by the native helper processes
  (IDMGrHlp/IDMNetMon/IDMVMPrs), and the extension's `captured.html` is a
  transfer-confirmation page, not the chooser.
- INFERRED: the panel is a per-page state machine over detected candidates:
  collapse to a pill, expand to a checklist, and dispatch "video", "music" or
  "both" as one batch to the native side. The native side must learn the page
  URL for the Referer header, because media hosts reject hot-link transfers
  without it. Progressive http(s) media only - HLS/DASH manifests and blob:
  URLs are not downloadable files.
- PLAN: clean-room equivalent split across the same two halves. `media.js`
  (content script) detects candidates in DOM order (currentSrc/src and
  `<source>` children, `og:video(:url|:secure_url)`, `og:audio(:url|:secure_url)`,
  `twitter:player:stream`, media-extension anchors), skips blob:/data: and
  .m3u8/.mpd, names entries from the URL basename else a sanitized page title,
  and renders its own Shadow-DOM panel (floating pill -> card with checkbox
  rows + Video (n) / Music (n) / Both (n), dedupe, debounced MutationObserver,
  URL-change reset). `background.js` validates the batch, injects
  `referrer` from `sender.tab.url`, caps 64 and forwards it via
  `chrome.runtime.sendNativeMessage` to the host. `Gannet.Host` grew the batch
  protocol (`{items:[…]}` in, normalized/deduped/validated, forwarded to the
  `Gannet.Capture` pipe, camelCase ack out) while keeping the legacy `{url}`
  path. Shell `CaptureService` routes a batch straight to `CaptureMedia` (no
  dialog - the panel is the consent surface); the legacy single-URL path keeps
  the File Info dialog. `DownloadManager` gained an optional referrer that is
  persisted on the row (`Referrer`/`ParentUrl`) and applied as
  `HttpClient.DefaultRequestHeaders.Referrer`, so probe, range and every
  segment request send it; the per-row client cache keys on it, and resume
  re-applies it from downloads.json because the journal never needed it.
- VERIFY: harness served a page referrer with two media paths and one hostile
  referrer, with `--require-referer` returning 403 on mismatch. Batch of three:
  STATES=3|3|5, SIZES=300000|150000|0, CATEGORIES=Video|Music|Video,
  REFERRERS and STORE_REFERRERS both persisted exactly, bad-referrer row
  reported `Probe failed: HTTP 403`, files byte-identical; protocol path fed
  through the real host binary acknowledged `{"ok":true,"count":2}` and
  completed 2 rows with the referrer and exact bytes. Playwright on a synthetic
  page detected 6 candidates (2 video tags, 1 nested source, 2 meta, 1 anchor
  with query), skipped blob: and .m3u8, and the Both button sent all 6 with
  both kinds. M17 18/18, M20 19/19, M21 12/12, M22 15/15 re-ran green.
- NOTE: detection is progressive-media only (no HLS/DASH merging, no DRM or
  signature circumvention). Content scripts run in the top frame only, so media
  inside cross-origin iframes is out of scope for V1; a page's own `<source>`
  children are still covered. The panel names are suggestions - the server's
  Content-Disposition still wins when present, as with any other download.

## M24 - network stream tap + HLS downloader

- OBSERVED: JioHotstar (The Legend of Hanuman) plays through `blob:` MediaSource
  elements, so the DOM carries no file URL; the reference download manager still
  offers that episode and produces a playable local file. Network-wise the page
  pulls an HLS master playlist plus media segments (and a key URI for encrypted
  renditions).
- INFERRED: no DOM-only detector can see this. A `webRequest` tap for
  `.m3u8`/`.mpd` paths is needed, and the downloader must assemble the stream
  itself (variant choice, key fetch, segment concatenation). Unencrypted or
  AES-128 content is reproducible; SAMPLE-AES / Widevine / PlayReady are DRM and
  out of scope by the clean-room rule.
- PLAN: extension `background.js` grew a per-tab stream registry fed by
  `chrome.webRequest.onBeforeRequest` (host permissions already covered
  http/https; registry capped at 32, deduped by URL, cleared on the tab's
  main_frame request and on tab close). `media.js` polls that registry every
  2.5 s (`gannet-streams` / `gannet-streams-clear`), merges entries into the same
  chooser as DOM candidates (`kind:"stream"`, `stream:"hls"|"dash"`, teal
  badge, video counts), and sends `stream` through the existing batch protocol.
  Shell rows gained `StreamType` (`Row` + persisted store) and the queue routes
  them to `RunStreamRowAsync`; HLS rows probe/run through the new
  `HlsDownloader`, DASH fails fast with a clear message.
- PLAN (HLS core): `HlsPlaylist` parses master/media playlists (attribute lists,
  quoted values, BYTERANGE, EXT-X-MAP, EXT-X-KEY), sorts master variants by
  bandwidth desc, and refuses DRM (SAMPLE-AES/SAMPLE-AES-CTR, any non-identity
  KEYFORMAT, method other than NONE/AES-128) with `HlsDrmException`.
  `HlsDownloader.PrepareAsync` HEAD-probes the init map and first 8 segments,
  extrapolates the total, and builds a plan; runs fetch the AES-128 key
  (explicit IV else media-sequence IV), decode each part in parallel, concat in
  order into `.part`, then move to `.ts` (or `.mp4` when an init map exists).
  HLS rows do not resume across restarts (no journal v1; NeedsFreshProbe).
- PLAN (shell/UI plumbing): `--smoke-hls-report/url/referrer/drm/dir` drives a
  headless run (report STATES/NAMES/STREAMTYPES/CATEGORIES/REFERRERS/FILE
  BYTES/HASH), `--smoke-hls-restore-report` reports restored rows. Harness
  `--serve-hls <dir>` serves fixtures with Range + optional
  `--require-referer`, logging every `HLS_REQ`.
- VERIFY: `gannet-hls-e2e.ps1` (ports 32427/32428) builds an AES-128 fMP4 720p
  fixture (init 512 B; segments 120016/127008/134016 cipher bytes; IV
  DEADBEEF00112233445566778899AABB), lists a clear TS 360p variant at lower
  bandwidth, and a SAMPLE-AES DRM playlist. Run A downloaded the 720p variant
  (381512 bytes) hash-equal to the plaintext concat, state Completed, category
  Video, store StreamType hls, no `.part`, harness log proves the 360p variant
  was never touched, key/init/three segments all fetched, zero 403s; the DRM
  row ended Error with the DRM message and wrote no file. Run B fed the same
  two items through the real `Gannet.Host` native-messaging binary and repeated
  the assertions (ack ok, 2 rows, referrer persisted). Run C restarted the
  shell and confirmed both stream rows restore from downloads.json alone
  (2 rows, states 3|2 - restore policy maps error to retryable Paused, names
  and stream types intact). 41/41 asserts pass.
  `gannet-ext-e2e.cjs` (Playwright + Edge loading the unpacked 0.3.0 extension)
  fetched one HLS URL twice plus a second HLS and a DASH URL from a page: the
  panel showed exactly 3 rows (dedupe), badges hls/hls/dash, names
  master/drm/manifest, footer `Video (3)`, and a navigation cleared the list
  (8/8 asserts). M23 media e2e 26/26 and M17 add e2e 18/18 re-ran green; Core
  suite 23/23.
- NOTE: this is a stream downloader, not a DRM bypass. Encrypted renditions
  that use SAMPLE-AES or a proprietary key system are rejected at parse time.
  Cookies/User-Agent/Origin spoofing are not plumbed yet - if a site gates the
  manifest on session cookies the tap still sees the URL but the fetch may 403;
  that is the next diagnostic if the JioHotstar retest fails. DASH is detected
  and listed but reports "DASH streams are not supported yet" when started.
  Extension must be reloaded (0.3.0) for the new tap to exist; the panel polls,
  so a newly observed stream appears within ~2.5 s.

## M25 - DASH downloader (JioHotstar parity)

- OBSERVED: on JioHotstar the reference panel lists one `DASH` row named
  `master-3b03972c39-1685525737234` and offers six qualities for a 23m56s
  episode: 240p 300 kbps, 360p 520, 480p 724, 720p HD 1684, 1080p HD 2316 and
  1080p HD 4305. The page plays through MSE `blob:` elements, so the manifest
  URL only exists in the network tap. Playback is behind a login; a temp-profile
  probe landed on `#mp-login`, so the MPD body and its response headers are
  still unobserved. The captured URL is already signed/authorized by the page.
- INFERRED: a DASH download needs the MPD parsed into representations, a video
  rendition and an audio rendition fetched separately, then concatenated and
  remuxed into one playable MP4. `ContentProtection` means DRM and is out of
  scope. Windows Media Foundation can do the remux without any third-party
  binary, consistent with the clean-room rule.
- PLAN (core): `DashManifest` / `DashManifestParser` handle MPD, Period and
  AdaptationSet inheritance, BaseURL at every level, SegmentTemplate
  (`$RepresentationID$`, `$Bandwidth$`, `$Number$`, `$Time$`, `%0Nd`) with
  duration or SegmentTimeline, SegmentList media/range, and a limited
  SegmentBase (one full BaseURL file). Only the first Period is used; dynamic
  MPDs are rejected. Direct `ContentProtection` on Period/AdaptationSet/
  Representation marks the rendition protected, and selection throws
  `DashDrmException` instead of downloading. `DashDownloader.PrepareAsync`
  HEAD-probes the init plus the first eight segments of each chosen track to
  estimate bytes, then `RunAsync` fetches init/segments to temp parts with three
  retries, concatenates each track in order, and hands both to `DashMuxer`.
  The muxer starts Media Foundation once, opens two source readers, writes into
  one sink writer, copies samples, and `Finalize_`s to `output.mp4`; the result
  is moved onto the target. Output extension is `.mp4`. DASH rows do not resume
  across restarts.
- PLAN (shell/extension): `DownloadRow`/`PersistedDownload` gained
  `DashVideoId`/`DashAudioId`, threaded through `AddPendingRow`,
  `AddFromUrlAsync`, capture items and the native host DTOs; the queue's
  `RunStreamRowAsync` routes `streamType == "dash"` to the DASH downloader
  (DRM rejection happens before `EnsureTargetExtension`, so a refused row keeps
  its extensionless name). Restore already persisted the stream fields.
  `background.js` cannot use `DOMParser` in an MV3 service worker, so it fetches
  the MPD text with `credentials:"include"`, `cache:"no-store"` and the page as
  referrer (retrying without the referrer on failure) under a 4 MiB cap via
  `gannet-dash-manifest`; `media.js` parses it, expands one row per clear video
  representation (ascending bandwidth, highest checked) with the clear main-role
  audio auto-selected (highest bitrate within that role; otherwise highest clear
  audio), hides protected video rows, dedupes by URL plus both
  representation ids, and retries a failed fetch after 30 s. Smoke flags
  `--smoke-dash-report/url/referrer/video/audio/drm/dir` and
  `--smoke-dash-restore-report` drive the headless path.
- VERIFY: `gannet-dash-e2e.ps1` (port 32431) serves a trimmed `e2e.mpd`
  (`PT7S`, two 4 s video segments and two audio segments), a `drm.mpd` with
  `ContentProtection`, and a referrer-gated logging server. Run A (direct
  capture) ended `STATES=3|5`, `NAMES=dash-sample.mp4|dash-drm`,
  `FILE_BYTES=276818|0`, `ROW_BYTES=276818|0`, categories `Video|Video`,
  stream types `dash|dash`, both DASH ids preserved in rows and store, target
  `...\Video\dash-sample.mp4`, MP4 carries `moov`, two `trak`, `avc1` and
  `mp4a`, no `.part`, and the DRM row reports `DRM-protected stream (not
  supported)` with no file. The server log proves manifest, video init/two
  segments and audio init/two segments were fetched, the DRM manifest was
  fetched, every request carried the referrer, and there were no `DENY`/`MISS`.
  Run B fed one item through the real `Gannet.Host` framing: ack
  `{"ok":true,"count":1}`, terminal row with both ids and a 276818-byte MP4.
  Run C restarted the shell and restored that row from downloads.json alone
  with `STREAMTYPES=dash`, `CATEGORIES=Video` and both ids. 50/50 asserts pass.
  First run exposed a stale `Gannet.Host.dll` (built before the DASH fields);
  rebuilding the host fixed the four Run B/C id assertions. Regressions: Core
  30/30 (7 DASH tests), HLS e2e 41/41, add 18/18, media 26/26, extension 8/8.
- NOTE: this is not a DRM bypass; protected representations are rejected at
  selection. Cookies/User-Agent are still not plumbed; the observed Hotstar 403
  was not a cookie/UA failure but a dropped `hdnea` query (see M25a). The live
  Hotstar MPD shape is now observed: 6 H.264 video and 21 AAC audio
  representations (7 languages x 3 bitrate tiers), H.264/AAC fMP4. A fresh-token
  download retest is still required. Extension version for this chunk is 0.4.0.

## M25a - live JioHotstar 403: signed-query propagation (2026-10-23)

- OBSERVED: the two persisted Hotstar rows are `State=5` (`DownloadState.Error`),
  not Running, with `Response status code does not indicate success: 403
  (Forbidden).` The UI text `downloading...` was stale. Row 1 attempted at
  `LastAttemptUtc=2026-10-23 10:54:24` against manifest `exp=1792753430`
  (`11:03:50 UTC`, `16:33:50` local); the token still had ~9 minutes. Row 2's
  token expired at `1792753576` (`16:36:16` local). Both tokens are now expired.
- OBSERVED: the signed manifest is
  `https://hses4-vod-jiol.cdn.hotstar.com/videos/hotstarint/thelegendbegins/1260052109/1260052204/master-3b03972c39-1685525737234.mpd?hdnea=exp=1792753430~acl=/videos/hotstarint/thelegendbegins/1260052109/1260052204~ttl=1800~...`
  (HMAC omitted). The `acl` covers the relative segment paths. The cached MPD
  (`%TEMP%\gannet-cache-mpd-0.xml`) has no `BaseURL`; its video/audio templates
  are relative (`video/avc1/8/init.mp4`, `.../seg-N.m4s`, etc.).
- OBSERVED: video bandwidths are `307428, 532500, 742046, 1725117, 2372543,
  4408552`; `floor(B/1024)` gives `300, 520, 724, 1684, 2316, 4305` kbps, matching
  IDM's six labels. The real MPD has 6 video and 21 audio representations; the
  Hindi adaptation is the only `Role=main` audio, while Telugu is the highest
  audio by 39 bps (`129665` vs `129626`). The existing row therefore carried the
  Telugu id `audio_1611131319584/te/mp4a/3`; this was a second selection defect.
- INFERRED: `new Uri(base, relative)` drops the manifest query when the relative
  URL has a path, so init and every media segment were requested without
  `hdnea` and the CDN returned 403. The signed ACL is inherited by those paths;
  an explicit query on a relative URL must still win, and a token must not be
  propagated cross-origin.
- PLAN: `DashManifestParser.Combine` now resolves and calls `InheritQuery`: if
  the base has a query, the resolved URI has none, and scheme/IDN host/port
  match, it reattaches the base query via `UriBuilder`; otherwise it leaves the
  URI unchanged. `DashRepresentation` gained `IsMain`; audio parse/sort and
  `DashDownloader.SelectAudio` prefer a clear `Role=main` rendition, then
  highest bandwidth. `DashRepresentation.Quality` uses `Bandwidth / 1024`.
  `media.js` mirrors the main-role preference and 1024-based label.
  `DownloadRow.TargetPath` now raises `TargetPath`, `FileNameText` and
  `SavePathText`; `DashDownloader` throws a path-only 403 error instead of a
  query-bearing exception.
- VERIFY: Core suite `34/34` (new: signed-query inheritance, explicit-query
  precedence, IDM binary kbps, main-role audio preference). A one-off parser run
  against the real cached MPD with a synthetic signed URI returned 6 videos / 21
  audios, `audio/hi/mp4a/3` first, and the synthetic `hdnea` on every init and
  segment URI. `dotnet build Gannet.sln` succeeded with 0 errors (4 pre-existing
  nullable warnings); `node --check extension\media.js` passed. Live segment
  fetch remains pending a fresh signed token.
- NOTE: existing rows retain their old targets
  `...\Video\1080p · 4409 kbps.mp4` and `... (1).mp4`. A fresh row should target
  `1080p · 4305 kbps.mp4`. Do not reuse the expired URLs; reload the signed-in
  Hotstar page, reload unpacked extension 0.4.0, and add a new DASH row.

## Entry 2026-10-23 - IDM 6.43 Download Panel Info Dialog & Position Reset Parity

- **IDM Help Dialog ('?' button):**
  - Dimensions: 401x212 px window with 6px rounded corners and drop shadow.
  - Title bar: #cfaf6e active warm gold title bar with 'IDM Download Panel' text and close button.
  - Body: Material blue circle (#0f8cdb, 34px) containing white serif italic 'i' glyph.
  - Text:
    - Paragraph 1: 'This is IDM download panel.\nIt can be customized or turned off on \'IDM-> Options dialog-> General tab\''
    - Paragraph 2: 'This panel can be moved around by dragging it with the mouse pointer, and double click on its surface restores the initial position.'
  - Footer: #f0f0f0 light grey footer bar with a standard Windows 'OK' button (#fdfdfd, blue border #0078d7, 74x23 px).
- **Position Reset Mechanism:**
  - Implemented 'dblclick' event listener on .idm-bar surface that clears customPosition and resets the panel coordinates back to its dynamic anchor above the target video element.

## M26 - Browser takeover + cookie/UA/referrer handoff (2026-10-24)

- OBSERVED: IDM 6.43 B15's extension takes over capturable navigation and
  hands the native side URL, method, referrer, cookies, user-agent and proxy
  context (docs/01-idm-parity-spec.md:61). Chrome MV3 removed blocking
  `webRequest`, so a response-body/content-type takeover cannot be replicated
  exactly; the extension must combine link interception with the browser's
  download lifecycle and document the residual gap.
- PLAN (extension): `takeover.js` runs at `document_start` in every frame,
  intercepts trusted left-clicks on `a[href]` with a capturable path or
  `download` attribute, prevents the browser navigation, and asks the worker to
  send the URL. Ctrl/Meta force capture; Alt/Shift bypass. On host failure it
  reports `gannet-fallback`, then navigates so the browser download still starts.
  `background.js` adds `cookies`/`downloads` permissions, `captureAuth()` using
  `chrome.cookies.getAll({url})` (30 s exact-URL cache, 64-cookie / 64 KiB
  caps), and `downloads.onCreated` interception that cancels the browser copy
  only after the native host acks. `fallbackUntil` (URL) plus `fallbackTabs`
  (tab, 15 s TTL) prevent redirect-induced re-capture loops; tab close clears
  both. Action/context-menu/media batches all attach UA + cookies.
- PLAN (native host / shell): `CaptureMessage`/`CaptureItem`/`DownloadRow`
  carry `BrowserCookies` + `UserAgent`; host and shell sanitize both; the host
  inherits top-level auth for batched items unless the item overrides it.
  `DownloadManager.BuildClient` injects cookies into a per-row
  `CookieContainer` scoped to the captured URL, preserves secure/httpOnly/
  expiry, and sets Referer/UA; the client cache key includes a SHA-256 of the
  cookie set so auth never leaks across rows. The UA header is now set only
  when a nonblank browser UA was captured (the earlier Chrome/130 fallback was
  removed). `FileInfoDialog` probes with the same capture metadata, and drops
  cookies/referrer if the operator edits the URL to a different host.
  `RunYouTubeRowAsync` writes the cookies to a temporary Netscape cookie file
  and passes `--cookies`/`--user-agent` to yt-dlp, deleting the file in
  `finally`.
- VERIFY: an integration harness referenced the current Shell/Core build and
  downloaded from a local Python server that returns 403 unless
  `Cookie: sid=abc` and `User-Agent: TestUA/1.0` are present. The row ended
  Completed with a byte-identical 65536-byte file; the server log showed the
  cookie and UA on both the HEAD probe and the GET. A reflection harness over
  the real `Gannet.Host.dll` proved batched items inherit top-level
  cookies/UA, per-item auth overrides it, and the legacy `{url}` path inherits
  both (PASS). Earlier host pipe smoke also passed with per-item auth. Shell
  build green (only the four pre-existing nullable warnings); `node --check`
  passed for `background.js`, `takeover.js`, `media.js`.
- NOTE: browser cookies are persisted in downloads.json so a resumed protected
  download still works; they are not encrypted yet, which is a security-review
  item. Automatic takeover cannot match IDM's MIME sniffing under MV3 (see
  README). Firefox/Opera/Brave native-host registration is still manual and
  distribution remains incomplete. Extension version 0.5.0.

## M27 - Per-queue scheduler + Scheduler dialog (2026-10-24)

- OBSERVED (contract of record: docs/01-idm-parity-spec.md:122-131, clean-room
  behavioral reference): queues comprise a main queue plus any number of
  custom queues; the scheduler dialog has Schedule and "Files in the queue"
  tabs; one-time downloads versus periodic synchronization is selectable only
  for custom queues; schedules use Start download at / Stop download at HH:MM;
  Start Now sits beside Edit/Duplicate/Delete queue management; a failed file
  moves to the end of the queue and is retried every 30 s indefinitely unless
  a per-queue retry cap is set; after-queue actions are Hang up modem, Turn off
  computer (+ force), Sleep, Hibernate, and Open the following file; the
  machine can be woken to start a scheduled queue; download-limit quota pauses
  the queue and resumes it later. The local `DownloadManager\Scheduler`
  registry subtree remains empty, so runtime semantics come from the UI
  contract rather than registry defaults.
- INFERRED (own design): a queue is a definition (`QueueDefinition`) plus the
  existing row lane label; "General" is the implicit main queue and cannot be
  periodic. Starting a queue resumes every Paused/Cancelled/Error row in lane
  order; a periodic queue re-arms only inside its start/stop window and only
  when startable rows exist. Failures are re-queued at the back of the
  manager FIFO by `RetryRow` after the per-queue delay, so other same-lane
  files proceed first. After-actions are armed only by a scheduler start and
  fire only on a natural drain; manual Stop and Stop-at-window stops disarm
  them. The wake timer uses a kernel waitable timer with the resume flag so it
  is meaningful only while the OS is suspended.
- PLAN: `QueueDefinition` in `AppSettings.Queues` carries Name, IsPeriodic,
  StartTime/StopTime, PeriodMinutes, RetryLimit (0 = unlimited),
  AfterAction/AfterActionFile/ForceClose, WakeToStart and LastStartDay.
  `DownloadManager` gained `RowFinished` (quota/pump-preserving completion
  signal), `StartQueue`, `RetryRow`, `PumpQueued`, and an optional queue on
  `AddPendingRow`. `QueueScheduler.cs` adds a 1 s runtime per lane: daily
  one-shot via `LastStartDay`, periodic via `LastPeriodicStart + PeriodMinutes`
  inside the window, stop-at enforcement, 30 s (configurable internally)
  retries, drain detection, quota-day roll, wake scheduling, and the six
  after-actions. `SchedulerDialog` (own XAML) exposes queue add/duplicate/
  delete, Schedule fields, and a Files-in-queue GridView with move up/down and
  remove-to-General; OK commits a cloned working copy. The queue tree gains
  custom leaves with Start/Stop/Scheduler/Duplicate/Delete context actions and
  a `Q:` filter branch; the toolbar Scheduler / Start Queue / Stop Queue route
  through the same methods. Smoke hook `--smoke-qschedule[-name|-urls|-dir|
  -retry-sec|-max]` plants paused rows, arms an always-in-window one-time
  schedule, and logs START/RETRY_WAIT/RETRY/DRAIN/FINAL_RETRY.
- VERIFY: full Shell build green (four pre-existing nullable warnings).
  `qsched_smoke.py` served two 131072-byte files on port 32419; the first GET
  of `/retry-once.bin` returned HTTP 500 once, later GETs (including Range)
  returned 200/206. `ScheduledQ` started by the real 1 s tick, logged
  `SMOKE_SEED rows=2`, `START daily rows=2`, `RETRY_WAIT attempt=1`, retried
  after the 2 s test delay, drained, and reported `FINAL_RETRY=1`; both files
  landed byte-exact (131072 each), `QSCHED_SMOKE=PASS`. The first sampler
  version treated a transient Error as drained and fired FINAL before the
  retry; it now requires all lane rows Completed plus an inactive runtime that
  had actually started. The M14 named-queue e2e harness is not present in the
  repo, so queue lane behavior was not rerun this round; it was last verified
  15/15 under M14 and the lane code was not changed by this chunk.
- NOTE: periodic synchronization currently re-runs startable rows but does not
  compare completed files against server Last-Modified, so changed remote files
  are not re-downloaded yet. A tracked row manually paused while its queue is
  active keeps the drain/after-action from completing until it is resumed or
  the queue is stopped. Quota day-roll resumes every tracked Paused row of an
  active queue, including one the operator paused by hand. Hang up modem is a
  deliberate no-op (no dial-up stack). Scheduler dialog layout is our own, not
  a copy of the reference. Wake-from-sleep was scheduled successfully but not
  exercised across an actual suspend/resume cycle.
- FOLLOW-UP (2026-10-25, shutdown after-action): safe end-to-end proof of the
  `shutdown` after-action. A temporary `shutdown.exe` shim placed in the app
  output directory (first in `CreateProcess` search order) logged its arguments
  instead of shutting down. A seeded one-row `ShutdownTestQ` with
  `AfterAction=shutdown`, `StartTime=00:00`, and a localhost 4096-byte file
  drained through the real 1 s scheduler; the row reached State=3 and the shim
  log recorded exactly `SHUTDOWN /s /t 0` (no `/f` because `ForceClose=false`).
  Live app data was backed up and restored afterwards (2 user rows preserved),
  the shim and HTTP server were removed, and no real shutdown occurred.
  Evidence: `%TEMP%\opencode\gannet-fake-shutdown.log`; backup
  `%TEMP%\opencode\shutdown-smoke-backup-20261025-174802`.

## M28 - Download Progress and Download Complete dialogs (2026-10-24)

- OBSERVED (contract of record: docs/01-idm-parity-spec.md §4.2 items 3-4):
  IDM exposes a live per-task progress window with segment bars (pink start
  positions, blue downloaded, dim remaining), current/average speed, ETA,
  connection states, resume support, and Pause/Stop/Hide/cancel-and-delete;
  the start view is configurable as Show / Show minimized / Don't show. A
  completion dialog reports file, path, category, size, average speed and
  transfer time with Open / Open Folder / Close, and can be suppressed in
  Options -> Downloads. Exact IDM dialog geometry and strings were not
  observed during this chunk; layout is our own clean-room design.
- PLAN (state/timing): `DownloadRow` records `StartedUtc`/`CompletedUtc` and
  active transfer time via a Stopwatch pair stopped across Pause, so average
  speed and transfer time exclude paused intervals. `AverageSpeedText`,
  `ElapsedText`, `SpeedText`, `TimeLeftText` and `CanResume` feed both dialogs;
  timing fields persist in downloads.json, restore on startup, and reset on
  redownload. `AppSettings.ProgressStartView` (`show|minimized|never`) and
  `ShowDownloadCompleteDialog` are exposed on the Settings → Downloads tab.
- PLAN (progress window): `DownloadProgressDialog` (600x440 since the
  2026-10-30 layout fix; originally 600x400, own XAML, 250 ms refresh) draws
  the base remaining range then one remaining/downloaded bar plus a 2.5 px
  pink start marker per `ConnectionSnapshot`; it falls back
  to a single aggregate bar when live snapshots are unavailable. Chips read
  `C<n> seg<n> downloading|pending|done` or `single stream`. Stats show save
  path, size, live/average speed, time left, transferred, active time and
  resume support. Pause/Resume toggles by row state, Stop cancels and keeps
  files, Hide hides without losing tracking, and Cancel calls the
  delete-partial path when its checkbox is set. Double-clicking the row
  reopens a hidden progress window.
- PLAN (complete window): `DownloadCompleteDialog` (540x316) is modeless,
  owned by the main window, and shows file, path, category, size, average
  speed and transfer time. Open is enabled only while the file exists; Open
  Folder selects the file in Explorer. The dialog is created only for rows
  that completed during this run (not restored historical rows) and is
  suppressed by the Options checkbox.
- PLAN (lifecycle): `MainWindow` tracks live progress/complete dialogs per
  `DownloadRow`, syncs them on the 250 ms UI tick, closes progress windows on
  terminal states, and re-arms the one-shot completion edge when a completed
  row is redownloaded. Cancel-and-delete records the request, lets the engine
  settle, then removes the row and partial file; a completed race keeps the
  file. Cancel during the probe phase is a no-op.
- VERIFY: Shell build green with only the four pre-existing nullable warnings.
  `dialogs_smoke.py` served a throttled 4 MiB range-capable file on port 32427,
  backed up/restored settings.json and downloads.json, and exercised four
  phases through `--smoke-dialogs-report|url|dir`: live dialogs, both
  suppression paths, minimized start, and cancel-and-delete. Result
  `DIALOG_SMOKE=PASS`: progress shown at 50.0%, 13 canvas bars, 4 chips,
  average/live speed 1.2 MB/s, time left `<10s`, resume supported, normalized
  window; Pause produced `paused (resumable)` + Resume button and resumed
  Running; complete dialog showed dialog.bin, 1.2 MB/s, 3 s, openable,
  4194304 bytes; suppression/minimize flags true; partial file existed before
  cancel and both row and file were gone after. Progress and complete PNGs
  were captured with RenderTargetBitmap and visually reviewed; the first
  render exposed a rate-window bug (live speed stayed `--` for a sample at
  1.6 s because the estimator required a >1.5 s delta), fixed by accepting a
  >=0.9 s sample window, and both windows were tightened from 470/340 to
  400/316 px after the review showed unused bottom space.
- NOTE: HLS/DASH/yt-dlp rows have no per-segment snapshots, so the progress
  window uses the aggregate bar; `CanResume` is false for those stream types.
  Very fast downloads may finish before the first dialog refresh, in which
  case only the completion dialog is visible. Restored completed rows and
  rows completed before this run start do not raise the completion dialog.
  Both dialogs use our own palette/layout, not a copy of IDM's pixels or text.

## M29 - Properties dialog parity (2026-10-24)

- OBSERVED (contract of record: docs/01-idm-parity-spec.md 4.2 item 5):
  IDM exposes a row Properties surface that can change the save path,
  description, URL, and server login (user/pass) of an item. Exact dialog
  geometry, tabs, and strings were not observed during this chunk; layout is
  our own clean-room design.
- PLAN (dialog): `PropertiesDialog` is 680 px wide with auto height: editable
  Address (URL), multiline Description, read-only Status/Size, a full editable
  "Save to" target path with Browse (folder picker preserves the file name),
  and a "Use server login" group with username/password. A validation pass
  requires an absolute http(s) or ftp URL and a fully qualified save path with a
  legal file name. For `Running`/`Probing` rows the URL, save path, Browse,
  and login fields are disabled with an explanatory note, while Description
  remains editable; text/password edits and the login checkbox set
  `AuthEdited` so the caller can distinguish a user-chosen credential from an
  untouched one.
- PLAN (apply): `DownloadManager.UpdateProperties` normalizes the requested
  path, uniquifies a changed target through `MakeTargetPathNamed` when another
  live file or row owns it, updates URL/description/auth, optionally clears
  browser capture (cookies/referrer/parent), and persists. `MainWindow`
  re-checks whether the row started while the dialog was open, detects a
  scheme/host/port change, clears the old login only when the user did not
  touch auth, clears browser capture for the new host, and routes URL or path
  changes through `RedownloadRow` (fresh probe, discarded journal,
  `ForceOverwrite`, front-of-queue). Description-only and login-only edits
  apply in place without restarting.
- PLAN (persistence): `MainWindow.OnLoaded` now restores `AuthUser`/`AuthPass`
  from downloads.json. They were already persisted by `FileInfoDialog` and
  `UpdateProperties`, but were silently dropped on startup before this chunk.
- VERIFY: build green with only the two pre-existing `CS8625` warnings at
  `MainWindow.xaml.cs(2617)`. A safe smoke backed up/restored the whole
  `%LOCALAPPDATA%\Gannet` tree, seeded a completed row with old credentials,
  and confirmed: the 680x500 dialog prefilled URL, save path, username, and
  password; `urlReadOnly=False` for a completed row; a colliding target became
  `props-new (1).bin`; description/user/password and the applied path reached
  downloads.json; the captured `properties.png` was visually reviewed. A
  second phase served a 65,536-byte file on port 32415, changed the save path
  and description on a completed row, then drove `RedownloadRow`; the fresh
  probe wrote `props-redown.bin` SHA-256-equal at 65,536 bytes, store State=3,
  and the new description persisted. Every assertion passed.
- NOTE: exact IDM Properties geometry/tabs remain unobserved. Identity edits
  are intentionally blocked for active rows (stop first) rather than mutating
  a live transfer; Description still applies immediately. A host change
  discards browser cookies/referrer/parent and an untouched login because they
  belong to the old origin. Credentials remain plaintext in settings/store
  (existing v1 limitation, DPAPI upgrade path). The apply path re-checks the
  row state but is not atomic against a queued row starting in the same
  dispatcher turn. The smoke is a temporary harness, not a repo-resident
  script yet.

## M30 - Options General integration toggles (2026-10-24)

- OBSERVED (contract of record: docs/01-idm-parity-spec.md 4.2 item 6): the
  reference Options surface exposes a General tab with launch/clipboard
  integration controls. Exact IDM geometry, strings, and defaults were not
  observed in this chunk; layout and wording remain our own clean-room design.
- PLAN (auto-start): `StartupRegistration` owns the per-user
  `HKCU\Software\Microsoft\Windows\CurrentVersion\Run` value named `Gannet`.
  `BuildCommand` quotes the running apphost; when the host is `dotnet.exe`, it
  emits a quoted `dotnet "<entry.dll>"` command instead. The Settings General
  tab's `AutoStartWithWindows` checkbox is initialized from the registry, not
  only from settings.json, so an installer-created or externally removed Run
  value is reflected truthfully. `OnOk` applies the requested state; on
  failure it shows a warning and keeps the dialog open rather than silently
  persisting a lie.
- PLAN (clipboard): `AppSettings.ClipboardMonitoring` defaults to true to
  preserve the pre-M30 always-on behavior. `App.OnStartup` reads it before
  creating `ClipboardMonitor`; `App.SetClipboardMonitoring(bool)` starts a new
  monitor or stops the existing one and reports `ClipboardMonitoringActive`.
  The Settings toggle therefore takes effect immediately after OK without an
  app restart. `ClipboardMonitor.IsRunning` exposes actual timer state for
  diagnostics.
- PLAN (persistence): both fields are part of the normal `AppSettings` save in
  `MainWindow.ApplySettings`; disabling clipboard monitoring does not delete
  the monitor, so re-enabling can reuse the same instance. The installer's
  existing Run value remains untouched by this dialog except when the user
  changes the checkbox.
- VERIFY: a safe smoke backed up/restored the whole `%LOCALAPPDATA%\Gannet`
  tree and the HKCU Run value, then drove the real dialog in two phases.
  Phase 1 (`autostart=true`, `clipboard=false`) reported
  `SETTINGS_DIALOG=width=600 height=660 tab=0`, `AUTOSTART_BEFORE=False`,
  `AUTOSTART_UI=True`, `CLIPBOARD_UI=False`, `COMMIT=True`,
  `AUTOSTART_REG=True`, `AUTOSTART_SAVED=True`, `CLIPBOARD_SAVED=False`; the
  Run value was the quoted dev apphost path and settings.json held
  `AutoStartWithWindows=true`, `ClipboardMonitoring=false`. Phase 2
  (`autostart=false`, `clipboard=true`) reported `COMMIT=True`,
  `AUTOSTART_REG=False`, `AUTOSTART_SAVED=False`, `CLIPBOARD_SAVED=True`;
  the Run value was deleted and settings.json held `false/true`. The captured
  `settings.png` (600x660, tab 0) was visually reviewed: second-phase state,
  auto-start unchecked, clipboard checked, tabs wrapped into three rows.
  Build was green after updating the XAML-compiler stub for the external
  server/sound handlers; only the two pre-existing `CS8625` warnings remained
  at `MainWindow.xaml.cs(2670)`.
- NOTE: the smoke suppresses clipboard monitoring by design, so it proves
  persistence and UI/registry parity but not a live clipboard on/off cycle;
  `ClipboardMonitoringActive` stayed false. The monitor's start/stop path is
  code-inspected only until a non-smoke runtime test is run. Auto-start points
  at the current executable path, so moving an unpackaged build leaves a stale
  Run value until the checkbox is re-applied. The General tab still contains
  disabled browser-integration, Keys, and panel-customization controls; this
  chunk does not close those, nor the remaining File types, Downloads,
  Connection, Proxy, and Sounds gaps in Options item 6.

## M31 - Options Downloads manual User-Agent (2026-10-24)

- OBSERVED (contract of record: docs/01-idm-parity-spec.md 4.2 item 6): the
  reference Options surface exposes a Downloads tab with a manual User-Agent
  override. Exact IDM strings, geometry, defaults, and empty-value semantics
  were not observed in this chunk; label and hint are our own clean-room text.
- PLAN (settings/UI): `AppSettings.ManualUserAgent` (default `""`) is part of
  settings.json. `SettingsDialog` owns an enabled `ManualUserAgentBox` on the
  Downloads tab; `ManualUserAgent` trims the input, the constructor seeds the
  box from settings, and `MainWindow.ApplySettings` writes it back.
- PLAN (resolution): `FileInfoDialog.EffectiveUserAgent` prefers a captured
  browser UA and falls back to the manual value; the background probe,
  provisional result, and final result all use it. `DownloadManager.
  AddPendingRow` applies `ManualUserAgent` when no caller UA is supplied, so
  manual, batch, import, and CLI adds inherit it; `DownloadRow.UserAgent` is
  persisted and drives `BuildClient`, the HLS/DASH `ClientFor` path, and the
  yt-dlp `--user-agent` argument. An empty value adds no header, leaving the
  HttpClient defaults and yt-dlp behavior untouched. Browser captures always
  pass their own UA and win over the setting.
- VERIFY: `ua-settings-smoke.ps1` backed up/restored app data and the HKCU Run
  value, seeded `Gannet-Prefill-UA/2.0`, and drove the real dialog. Reports:
  `MANUAL_UA_UI_MATCH=True`, `MANUAL_UA_SAVED_MATCH=True`,
  `SETTINGS_UA_MATCH=True`, `SETTINGS_DIALOG=width=600 height=660 tab=0`,
  `AUTOSTART_BEFORE=True`, `AUTOSTART_UI=False`, `CLIPBOARD_UI=False`,
  `MANUAL_UA_UI=Gannet-Prefill-UA/2.0`, `COMMIT=True`,
  `AUTOSTART_REG=False`, `SHOT=True`, `AUTOSTART_SAVED=False`,
  `CLIPBOARD_SAVED=False`, `MANUAL_UA_SAVED=Gannet-Prefill-UA/2.0`,
  `CLIPBOARD_ACTIVE=False`, `UA_SETTINGS_SMOKE=PASS`.
  `ua-smoke.ps1` then seeded `Gannet-UA-Smoke/1.0` and served a 65,536-byte
  file on port 32433: `REQUESTS=3`, `EXPECTED_UA_HITS=3`,
  `OTHER_UA_COUNT=0`, `ROW_UA=Gannet-UA-Smoke/1.0`, `ROW_STATE=3`,
  `FILE_LENGTH=65536`, `FILE_NAME=ua.bin`, `UA_SMOKE=PASS`; app data was
  restored afterward. Build was green after refreshing the shared Core
  assembly and adding `SiteLoginEditDialog` to the manual XAML compile
  project; only the two pre-existing `CS8625` warnings remained at
  `MainWindow.xaml.cs(2672)`.
- NOTE: the setting applies when a row is added; Properties does not expose
  per-row UA editing, and changing the option does not rewrite existing rows.
  Browser integration remains the preferred identity because it carries the
  real UA, cookies, and referrer. HLS/DASH and yt-dlp inherit the same row UA.
  The Downloads tab still shows disabled placeholders for show-start-dialog,
  queue-only, start-immediately-while-info, the queue panel, ignore-mod-time,
  duplicate/start policies, and virus checking. Exact IDM label/default/empty
  semantics remain unobserved.

## M32 - Options Downloads duplicate-link policy (2026-10-24)

- OBSERVED (contract of record: docs/01-idm-parity-spec.md 4.2 item 6): the
  reference Options surface exposes a duplicate-link handling choice on the
  Downloads tab. Exact IDM wording, default, and dialog geometry were not
  observed in this chunk; the combo labels and Ask dialog are our own
  clean-room text and layout.
- PLAN (settings/UI): `AppSettings.DuplicateLinkPolicy` (default `"ask"`) is
  part of settings.json. The Downloads tab now exposes an enabled
  `DuplicateLinkCombo` with tags `ask`, `overwrite`, `rename`, and `skip`;
  `SettingsDialog` seeds it from settings, its `DuplicateLinkPolicy` property
  returns the selected tag, and `MainWindow.ApplySettings` writes it back.
  Unknown or missing values parse as Ask.
- PLAN (detection): `DownloadManager.FindDuplicateLinks` trims the candidate
  URL, compares case-insensitively, and returns every row on that URL except
  rows in Error or Cancelled state. All add paths - manual File Info result,
  eager provisional start, browser capture, batch/import, and silent CLI -
  now call `MainWindow.AddDownloadAsync`, so the policy applies uniformly.
- PLAN (actions): Ask opens `DuplicateLinkDialog` (480 px, four choices:
  Overwrite, Rename, Skip, Cancel; Cancel maps to Skip). Smoke mode and silent
  CLI downgrade Ask to Skip so no modal can hang a headless run. Overwrite
  pauses a running duplicate, waits up to 5 s for Running/Probing to settle,
  deletes every matching target file, removes the rows, and deletes their
  journals before adding the replacement; if a target cannot be deleted the
  add is refused with a status line. Rename passes `forceUniqueName` through
  `AddFromUrlAsync`/`AddFromUrlDeferredAsync` so `MakeTargetPathNamed` picks
  the next `name (n).ext` even when the original is represented only by a row
  and no file exists on disk. Skip returns null without touching the list.
- PLAN (eager File Info): the eager-start hook returns null when the URL is
  already present, leaving the decision to the final Add path; a provisional
  row discarded on an edit is excluded from duplicate matching so it cannot
  prompt against itself.
- VERIFY: the safe settings smoke backed up/restored app data and the HKCU Run
  value, seeded `DuplicateLinkPolicy=rename`, and drove the real dialog:
  `SETTINGS_DIALOG=width=600 height=660 tab=0`, `DUPLICATE_UI=rename`,
  `COMMIT=True`, `DUPLICATE_SAVED=rename`; settings.json contained the
  persisted value. `dup-policy-smoke.ps1` used a completed seed row and
  `--smoke-dup-report/--smoke-dup-policy`: Skip reported `ADDED=False`,
  `SEED_REMAINS=True`, `SEED_FILE_AFTER=True`, `ROWS=1`; Rename reported
  `ADDED=True`, target `gannet-dup (1).bin`, `RENAMED=True`, `ROWS=2`;
  Overwrite reported `ADDED=True`, target equal to the seed path,
  `SEED_REMAINS=False`, `SEED_FILE_AFTER=False`, `ROWS=1`. Deferred adds
  reported `ADD_STATE=6` (Queued). Build was green with only the two
  pre-existing `CS8625` warnings at `MainWindow.xaml.cs(2808)`.
- NOTE: the Ask dialog is compiled and wired but has no automated interaction
  path, so its ShowDialog choice mapping is code-inspected only. Overwrite is
  destructive by design (all matching rows, target, and journal), and the
  replacement add is not transactional against a row that starts running in
  the same dispatcher turn. Exact IDM labels/defaults/geometry remain
  unobserved. The duplicate-start policy, virus check, and the other Downloads
  placeholders remain open; the duplicate policy item itself is closed.

## M33 - Store-loss guard + confirmed browser batches (2026-10-25)

- OBSERVED (incident): at 07:36 a ~30-item browser batch created 30 journals
  (07:36:05-07:40:08 local) and 29 persisted rows, including an orphan
  `https://packages-prod.broadcom.com/tools/frozen/linux/linux.iso`; spacing
  was ~5 s with `MaxConcurrentDownloads=3`. At 08:32:05 the 48-row /
  101,424-byte store became `[]`. The user explicitly denied clearing/deleting
  the list and said they only opened Edge. The 07:36 trigger remains unproven;
  the leading hypothesis is pre-existing queued rows in a running app's
  memory. The 08:32 writer is unknown; `OnClosing` ordering is compatible but
  PID timing is inconsistent. A snapshot of the post-clear state is preserved
  under `...\gannet-snapshot-20261025-0832\Gannet\`; 64 journals remain.
- PLAN (store guard): `DownloadStore.Save(ObservableCollection<DownloadRow>
  rows, bool allowEmpty = false)` returns `bool`. When the list is empty and
  `allowEmpty` is false, it never writes: `StoreHasRows()` selects
  `skip-empty` for a non-empty main or `.bak`, otherwise `skip-empty-clean`,
  and the call returns false. Empty writes are possible only with
  `allowEmpty: true` (explicit deletion) and audit `save-empty-allowed`.
  Writes go to `downloads.json.<guid>.tmp` then `File.Replace` (or `Move` when
  the target does not exist), with `downloads.json.bak` as the replace backup.
  `Load()` tries the main file, then `.bak` only when the main file is missing
  or corrupt; an intentional `[]` is authoritative and is not replaced by an
  old backup. `store-audit.log` is a small append-only diagnostic beside the
  store.
- PLAN (restore/delete): `MainWindow.OnLoaded` no longer skips the persisted
  list. It recreates every row, maps Completed to Completed and everything
  else to Paused, restores timing/size, and persists once only when at least
  one row was restored (an empty startup no longer rewrites the store).
  `DownloadManager`
  gained an `allowEmptyStore` path (`_persistAllowEmpty`, constructor fourth
  argument, `RemoveAt(row, allowEmptyStore)`); explicit delete/discard and
  duplicate-overwrite cleanup pass true so an operator can intentionally empty
  the list.
- PLAN (capture contract): `CaptureRequest(Items, IsBatch, AutoStart = false)`
  and `CaptureMessage.AutoStart` carry confirmation from native messaging into
  the Shell; `App.xaml.cs` calls `CaptureMedia(request.Items,
  request.AutoStart)`. `MainWindow.CaptureMedia(items, startNow = false)` sets
  `Held: !startNow`. `DownloadManager.AddFromUrlHeldAsync` adds through
  `AddPendingRow`, keeps stream/dash fields, sets `NeedsFreshProbe = true`,
  marks the row `DownloadState.Paused`, persists, and never calls
  `Enqueue`/`Pump`; it is therefore not in `_queue` and cannot be picked up by
  a slot-free pump. Explicit panel batches use `autoStart: true` and the normal
  `AddFromUrlAsync` path.
- PLAN (held persistence/scheduling): `DownloadRow.IsHeld` is persisted as
  `PersistedDownload.Held` (older stores default false). `StatusText` reports
  "held (waiting for confirmation)". `PendingScheduleRows` excludes held rows,
  `QueueScheduler.HasStartableWork` ignores them, and automatic periodic/daily
  queue starts call `StartQueue(..., includeHeld: false)`. A manual Start Queue
  uses `includeHeld: true`; `Enqueue`/`EnqueueDeferred` clear the flag, so
  Resume, Resume All, Resume Queue, Start Queue, redownload, and normal adds
  release it. This closes the earlier gap where held rows were Paused and the
  idle scheduler could re-enqueue them.
- PLAN (host/extension): `Gannet.Host` now distinguishes single legacy captures
  from batches. A single message emits `CaptureBatch` with `url`, optional
  referrer/name/kind/stream/dash ids, user agent, and cookies, `items: null`,
  `autoStart: false`; the Shell opens File Info. A batch emits `items` plus
  `autoStart`; `CaptureBatch` gained the single-capture fields, nullable
  `Items`, and `AutoStart`. `extension/background.js` `onMediaBatch` adds
  `autoStart: true` only for the explicit media-panel send; `sendItems` is not
  called by startup, history, or automatic page scans.
- VERIFY (store guard): `store-guard-smoke.ps1` (app-data backup/restore) ran
  with a two-row store: `STORE_GUARD_SMOKE=PASS`, `BLOCKED=False`,
  `COUNT_AFTER_BLOCKED=2`, `ALLOWED=True`, `COUNT_AFTER_ALLOWED=0`,
  `AFTER_ALLOWED=EMPTY`, `AFTER_BLOCKED_HAS_ROWS=YES`, `BACKUP_EXISTS=True`,
  `AUDIT_EXISTS=True`; audit contained `skip-empty` and `save-empty-allowed`.
  Restored from `...\store-guard-backup-20261025-105508`; live state verified
  `[]` with 64 journals, no `.bak`, no audit.
- VERIFY (held live): `capture-hold-live-probe.ps1` launched the real Shell
  with the pipe test surface. Initial 0; one unconfirmed item became 1 row
  State=2; a second became 2 rows State=2|2; a two-item batch became 4 rows
  State=2|2|2|2. `JOURNALS=64` (no new journals) and the HLS restore report
  had `ROWS=0`; app data restored from
  `...\capture-hold-live-backup-20261025-111234`.
- VERIFY (auto-start): one item with `autoStart:true` produced one row
  State=3 and a 4096-byte file. A two-item batch produced exactly two rows,
  both with 4096-byte files, one State=3 and one State=5 error (the error was
  reproducible only with the single-threaded Python HTTP test server and is
  not a guard failure). A separate two-item smoke once reported four rows
  (`STATES=3|3|2|2`) but was not reproduced by the clean one/two-item probes;
  contamination is suspected but not conclusively explained.
- VERIFY (host routing): `host-routing-smoke.ps1` spoke the native protocol
  directly. SINGLE produced a pipe line with `url`, `items:null`,
  `autoStart:false` and a count-1 ack; BATCH_AUTO produced two `items` with
  `autoStart:true` and count 2; BATCH_HELD produced one item with
  `autoStart:false` and count 1. `HOST_ROUTING_SMOKE=PASS`.
- VERIFY (held scheduler): a seeded store with one held row and one non-held
  Paused control (`HELD=1|0`) was launched with `--smoke-schedule
  --smoke-schedule-idle-sec 1`. The report showed `monitor=attached rows=2
  idle=True daily=False` and `TRIGGER idle rows=1`; the held row stayed
  State=2, the control row reached State=5, final store
  `HELD=1|0`. `HELD_SCHEDULER_SMOKE=PASS`; restored from
  `...\capture-held-scheduler-backup-20261025-112710`.
- VERIFY (deployment): `packaging\build-installer.ps1` (SDK 8.0.426) produced
  `dist\SetupGannet.exe`; `--smoke-install` passed every check and installed
  the Shell 11:44 build (531,456-byte DLL) and Host 11:33 build, with the NM
  manifest, Chrome + Edge keys, shortcuts, Run value, uninstall entry, and
  recovery guide. The installed-host routing smoke also passed all three
  single/batch-auto/batch-held cases. A final installed `--smoke-schedule`
  run kept the held row State=2 and moved the control row to State=5
  (`HELD_SCHEDULER_SMOKE=PASS`; backup
  `...\capture-held-scheduler-backup-20261025-115210`). The live store's one
  user row survived reinstall and every backup/restore smoke.
- VERIFY (empty save): a compiled probe against the installed Shell called
  `Save(empty,false)` then `Save(empty,true)`: `EMPTY_BLOCKED=False`,
  `STORE_AFTER_BLOCKED=False`, `BAK_AFTER_BLOCKED=False`, audit
  `skip-empty-clean`; `EMPTY_ALLOWED=True`, `STORE_AFTER_ALLOWED=[]`,
  `BAK_AFTER_ALLOWED=False`; `EMPTY_SAVE_GUARD=PASS`. Restored from
  `...\empty-save-backup-20261025-115612`.
- VERIFY (extension E2E): a fresh temporary Edge profile loaded the unpacked
  extension from `C:\REA\Gannet\extension` and evaluated `onMediaBatch` through
  CDP. The installed native host forwarded the batch to a listening
  `Gannet.Capture` pipe; the native reply was
  `{"ok":true,"count":1,"error":null}` and the pipe payload had one item with
  `autoStart:true`; `EXTENSION_E2E=PASS` after the final install.
- VERIFY (build/syntax): manual Shell compile green with only the two
  pre-existing `CS8625` warnings at `MainWindow.xaml.cs(2872,34)` and
  `(2872,40)`; the final `dotnet publish` build is also green. `node --check`
  passes for `extension/background.js` and `extension/media.js`;
  `manifest.json` parses as Gannet connector 0.5.0.
- NOTE: the 2026-10-25 11:44 installer deployment is live under
  `%LOCALAPPDATA%\Programs\Gannet`; the registered host is installed and the
  NM manifest/Run key point at it. An already-open Edge profile may still need
  an extension reload/restart if its service worker predates the new
  `background.js`; the fresh-profile E2E proves the on-disk extension. Root
  causes for 07:36 and 08:32 remain open, and recovery of the lost 48-row
  store from the 29 incident journals plus
  `ua-smoke\appdata-backup\downloads.json` remains optional.
- FOLLOW-UP (2026-10-25, Edge history): the 07:36 batch aligns with
  `https://chatgpt.com/c/6adc7d43-3858-83ee-89ff-cd7f52faf339` (“Test Android
  Security”), opened at 07:36:04 local. No Edge download was created at that
  time; the 30 incident URLs are direct installer/PDF links consistent with
  that page and also appear in Edge's historical download list. The likeliest
  trigger is therefore the old media panel's explicit `Download all` action on
  that page, not an automatic startup/history scan; the new held-batch path
  makes the same action non-destructive.
- FOLLOW-UP (2026-10-25, 08:32 writer): the 08:26/08:32 local app starts
  align with the 08:32:05 empty write. The tree at that moment still had
  unconditional `Persist()` in `OnLoaded`/`OnClosing` and the old
  `DownloadStore.Save` that writes `[]` whenever the in-memory row set is
  empty. The likeliest sequence is a forced stop/crash while the old
  non-atomic `File.WriteAllText` was truncating `downloads.json`, followed by
  a start whose `Load()` returned zero rows and whose unconditional
  `OnLoaded` persist wrote `[]`; the 08:26 UIAutomation launch failed with
  “app not running” and the 08:32 relaunch stayed alive (PID 10376), matching
  the 08:32:05 write. The exact interruption point is not provable from the
  surviving files, but the destructive code path is confirmed and is now
  blocked by the atomic store guard.
- FOLLOW-UP (2026-10-25, recovery audit): the 19-row backup + 30 incident
  journals form 49 rows / 43 unique URLs (six duplicate `proof.ovh.net` rows).
  Eleven PDF/script targets still exist under `Downloads`, `platform-tools`
  exists under `Downloads\ABDM\Compressed`, and most installer targets are
  absent. Recovery was declined by the user; the live one-row store was not
  modified.

## 2026-10-26 - replay guard hardening and M34 start-dialog behavior

- OBSERVED (replayed downloads): restarting the browser caused Chromium to
  emit historical `DownloadItem`s through `chrome.downloads.onCreated` as the
  extension service worker started. The first fix filtered on
  `state === "in_progress"` plus a 60-second `startTime` window; a restart could
  still re-emit an item whose start time was recent, and a host-down capture
  could be retried on every worker start.
- FIX (persistent id guard): `extension/background.js` now keeps
  `handledDownloadIds` in `chrome.storage.local` (cap 800, oldest evicted).
  The set is loaded once per worker, historical/non-capturable/fallback ids are
  remembered without a host call, and a fresh id is remembered before
  `sendCapture` so a failed host attempt is not replayed later. Manifest bumped
  to 0.5.1. This is extension-only; no shell rebuild or reinstall is needed.
- VERIFY (VM): `gannet-download-guard-test.js` stubs `chrome.storage.local`
  across two worker loads. Evidence: historical complete 0 calls, fresh 1,
  same-worker replay 0, old in-progress 0, worker-restart replay 0,
  worker-restart complete 0, fresh-after-restart 1, extension-owned 0;
  `STORED_IDS=[10,11,12,13]`, `GUARD_TEST=PASS`. `node --check` passes.
- M34 (Options Downloads): `ShowStartDialog` (default true) and
  `AddToQueueOnly` (default false) added to `AppSettings` and the real
  Downloads tab. Implicit intakes (`CaptureUrl` for browser/clipboard and
  `OfferDroppedData`) bypass `FileInfoDialog` when the start dialog is off and
  add through the shared duplicate/category pipeline; queue-only sets
  `Deferred: true`. Manual Add URL keeps the dialog. Settings smoke lines are
  `SHOWSTART_UI/SAVED` and `QUEUEONLY_UI/SAVED`; capture smoke is
  `--smoke-capture-report/--smoke-capture-url/--smoke-capture-dir` with
  `--smoke-settings-queue-only`.
- VERIFY (M34 E2E, `gannet-capture-e2e.ps1` port 32434): safe backup/restore of
  `%LOCALAPPDATA%\Gannet` and the HKCU Run value. Settings committed
  `SHOWSTART_SAVED=False`, `QUEUEONLY_SAVED=True`. Start mode: State=3,
  262,144 bytes, hash-equal, target `startdir\browser-name.bin`, no modal.
  Queue mode: State=6, no file, no journal. `CAPTURE_SMOKE=PASS` 16/16. The
  installed shell was restarted from `%LOCALAPPDATA%\Programs\Gannet\app`.
- BUILD: Shell Debug green, only the two pre-existing CS8625 warnings at
  `MainWindow.xaml.cs(2961)`; Core suite 54/54.
- OPEN: the live store remains 5 rows (four completed YouTube + one GitHub
  State=5) after restore; the `.bak` was rotated to the same 5 rows by the
  installed shell's normal startup save. The old 6-row `.bak` is still in
  `%TEMP%\gannet-live-backup-20261026-082909` if ever needed.
- OPEN: the replay guard is on disk but each already-open Edge/Brave profile
  must reload the unpacked extension (or restart the browser) to pick up
  connector 0.5.1. M34 is not yet in the installed shell until the installer
  is rebuilt/deployed.

## 2026-10-26 - M35 File types automatic-capture policy

- DESIGN (Options -> File types): automatic browser download takeover and
  clipboard URLs now share `Gannet.Core.Models.CaptureRuleSet`: a normalized
  extension allow-list (defaults mirror the connector), excluded sites
  (exact host / subdomain suffix / `*` `?` globs), excluded address fragments
  (substring, or wildcard glob anywhere in the URL), MIME fallback, and one
  `IsAutomaticCaptureAllowed` gate. An empty allow-list is authoritative and
  disables automatic capture. Explicit intakes (context menu, media panel,
  manual Add URL, drag-and-drop, CLI) deliberately bypass the gate; browser
  takeover filtering happens before the host handoff, clipboard filtering in
  `MainWindow.CaptureClipboard`.
- FIX (address wildcard fragments): the first policy VM run failed
  `allowed.test/private/*` because wildcard matching was anchored at the
  start. The UI describes address patterns as URL fragments, so Core and the
  extension now try the raw pattern and `"*" + pattern + "*"`; anchored
  patterns such as `https://host/private/*` remain covered. Core test theory
  gained anchored, unanchored, and `*/private/*` cases.
- FIX (takeover prefilter): `takeover.js` had checked exclusions against the
  page URL with anchored wildcards, while the worker checked the download
  target. The content-script prefilter now evaluates `anchor.href` with the
  same fragment-wildcard rule, so an excluded target is left to the browser
  and an allowed target on an excluded page still captures. Ctrl/Cmd and the
  `download` attribute still force through the type filter as before.
- FIX (guard test accounting): the earlier `fresh-in-progress nativeCalls=2`
  was a mock bug. Chrome calls `runtime.sendNativeMessage(application,
  message)`; `gannet-download-guard-test.js` treated the first argument
  (`"com.gannet.host"`) as the message, so the `gannet-config` fetch incremented
  the capture counter. After the two-argument signature fix the evidence is
  exactly one host call per fresh id and zero for every replay.
- FIX (first-start seed): a 0.5.0 profile that never ran the replay guard has
  no persisted `handledDownloadIds`, so the first restart after upgrading
  would fall back to the state/startTime heuristic. On the first worker start
  of a browser session the connector now calls `chrome.downloads.search({})`
  and marks every existing download id before examining any replayed
  `onCreated` item. A `chrome.storage.session` marker (`handledDownloadSessionStart`)
  survives MV3 worker restarts and is cleared on browser shutdown, so normal
  worker wakes skip the seed and a fresh triggering download is not marked
  historical. The seed awaits in `onBrowserDownload`, closing the startup race.
  VM: `SEEDED=[1,2]`; a browser-restart replay with a recent `startTime`
  produced zero host calls; a fresh post-restart download produced exactly one;
  a worker restart reused the session and did not call `downloads.search`
  again.
- SETTINGS/UI: the File types tab edits the allow-list and excluded-site list,
  restores `Default` lists, and opens `AddressExceptionsDialog` for the
  excluded-address list; `AppSettings.CaptureRules` persists in settings.json.
  `AutoSmokeSettings` now selects tab 1 when any of the three policy fields is
  supplied so `settings.png` proves the new UI. The reviewed screenshot is
  `%TEMP%\gannet-m35-smoke\settings.png` (600x660).
- HOST/CONNECTOR: `Gannet.Host` answers `{"type":"gannet-config"}` by reading
  `%LOCALAPPDATA%\Gannet\settings.json` and replying `ok`, `version`, `fileTypes`
  (null when absent, empty when explicitly disabled), `excludedSites`, and
  `excludedAddresses`. Connector 0.5.2 added the policy cache (0.5.3 carries
  the takeover prefilter fix) and caches it in `chrome.storage.local`
  under `captureRules` (60 s TTL, 15 s failure retry), applies the rules in
  `onBrowserDownload` using browser filename first then URL extension then
  MIME, filters `gannet-takeover` requests, and treats Ctrl/Cmd as an explicit
  force gesture. Config changes reach a running worker on the next TTL expiry.
- VERIFY (policy VM, `gannet-capture-policy-test.js`): 18/18 PASS. Custom type
  allowed; unlisted type ignored; exact and wildcard site ignored; address
  fragment ignored; suggested filename and MIME allow-listed; policy persisted;
  config-request reply carries all three lists; takeover allow/filter/force;
  worker restart reuses the persisted cache without a config fetch; empty list
  disables and round-trips as `[]`; host-down falls back to built-in defaults
  while still rejecting unknown types.
- VERIFY (takeover VM, `gannet-takeover-test.js`): 11/11 PASS. Config is
  requested on install; allowed target intercepted; excluded target site,
  excluded target address, unlisted type, and wildcard-excluded site left to
  the browser; Ctrl forces a normal and an excluded target; a `download`
  attribute forces an unknown type; an excluded page no longer blocks an
  allowed target; empty `fileTypes` disables link takeover.
- VERIFY (M35 E2E, `gannet-m35-e2e.ps1` + `gannet-host-config.js`): safe
  backup/restore of `%LOCALAPPDATA%\Gannet` and the HKCU Run value. With no
  settings file the real host replied `fileTypes:null`, empty site/address
  lists. The real Settings dialog committed `zip,exe,mp4,foo`,
  `blocked.test,*.camp.test`, and `allowed.test/private/*`; settings.json and
  the host reply matched. A fresh shell filter run reported zip / uppercase ZIP
  / exe / foo allowed; pdf, extensionless, blocked.test, sub.camp.test, and
  allowed.test/private/* rejected; cdn.other.test/a/private/b.zip allowed.
  `M35_SMOKE=PASS` 34/34. Live store restored to 5 rows and the installed shell
  restarted.
- BUILD: solution green, 0 errors, 7 warnings (3 pre-existing `DashMuxer`
  CA1416 + 4 CS8625 at `MainWindow.xaml.cs(3005)`); Core suite 88/88;
  `node --check` passes `background.js`, `takeover.js`, and `media.js`.
- DEPLOY: `packaging\build-installer.ps1` produced a 256 MB
  `dist\SetupGannet.exe`; `--smoke-install` passed every assertion (app/host
  files, NM manifest name/path/origins, Chrome + Edge NM keys, shortcuts,
  autostart, uninstall entry, recovery guide, `INSTALL-OK`). The existing
  `extension-ids.json` was preserved. Installed Shell/Host are dated 09:14; the
  installed host answered `gannet-config` with `fileTypes:null` against the
  restored live settings, the live store stayed at 5 rows, and the installed
  Shell was restarted at 09:17.
- OPEN: connector 0.5.3 requires a full restart of each open Edge/Brave
  profile before the M35 policy and replay guard are active there. A plain
  Reload was not enough in Edge: the profile still served the 0.5.0 service
  worker script cache (no `handledDownloadIds`, old `application/octet-stream`
  capture) after the reload, and only the browser restart forces a fresh worker
  registration. Policy edits then reach a running worker within the 60 s cache
  TTL.

## 2026-10-26 - M35a startup completion-sound replay fix

- SYMPTOM: opening the app played the completion sound once for every
  restored finished download ("if 5 downloads are there, then 5 times sound
  comes"). The same replay applied to the other once-per-row completion
  extras: server timestamp stamp, AV scan, and open-file/open-folder.
- ROOT CAUSE: `MainWindow.OnLoaded` restores persisted `Completed` rows, and
  the refresh edge's `_completedSeen.Add(row)` treated each restored row as a
  newly observed completion. `InvokeCompletedAction` had no historical guard,
  while the neighbouring `ShowCompleteDialog` already skipped rows whose
  `CompletedUtc` predates `_runStartedUtc`. The M19 extras only check the
  once-per-row set, so restore looked exactly like a live completion.
- FIX: one guard at the top of `InvokeCompletedAction`:
  `if (row.CompletedUtc is not { } completedAt || completedAt < _runStartedUtc.AddSeconds(-1)) return;`
  Historical rows skip stamp, AV, sound, and the completed-file action. The
  completion edge itself still runs and still populates `_completedSeen`, so a
  redownload clears/re-adds the row and re-arms the extras normally. Event
  sound triggers were not broadened or moved; only the complete, failed, queue
  started, and queue stopped transitions call `SoundService.Play` in this
  session.
- SEAM: `--smoke-restore-sound-report <path>` dispatches
  `MainWindow.AutoSmokeRestoreSound` at application idle. The seam enables all
  four configured event sounds, installs `SoundService.PlayHook` to record
  names without playing anything, runs the real refresh loop for five seconds,
  then appends `SOUND_EVENTS`, `SOUND_NAMES`, and `SEEN_COMPLETED` to the
  report (`ROWS` and `COMPLETED_ROWS` are written first). `SEEN_COMPLETED`
  proves the edge still fired; the verdict is that no sound event fired.
- VERIFY (red/green, `gannet-restore-sound-e2e.ps1` with live-data backup and
  restore): red run on the unfixed build produced `SOUND_EVENTS=3`,
  `SOUND_NAMES=DownloadComplete|DownloadComplete|DownloadComplete`,
  `SEEN_COMPLETED=3`. Green run on the fixed build produced
  `SOUND_EVENTS=0`, `SEEN_COMPLETED=3` with the live five-row store
  (4 Completed, 1 Paused). The same green run then enabled stamp/AV/sound,
  downloaded a fresh 262,144-byte file, and reported `STATE_FINAL=3`,
  `SOUND=True`, `STAMPED=2026-10-20T10:00:00Z`, `AV_RAN=True`, so the guard
  silences restore without disabling real completions:
  `RESTORE_SOUND_E2E=PASS`.
- LIMIT: the current event-sound set is completion, failure, queue start, and
  queue stop — there are no download-start, pause, or resume sounds yet.
- BUILD: solution green, 0 errors; this working tree's only warnings are the
  pre-existing `DashMuxer` `CA1416` set (3), with no `CS8625` remaining.
- DEPLOY: `packaging\build-installer.ps1` produced a 256 MB
  `dist\SetupGannet.exe`; `--smoke-install` passed every assertion
  (`INSTALL-OK`, 13/13 PASS lines including browser registration, shortcuts,
  autostart, uninstall entry, and recovery guide). The installed shell then ran
  `--smoke-restore-sound-report` against the real five-row store:
  `ROWS=5`, `COMPLETED_ROWS=4`, `SOUND_EVENTS=0`, `SEEN_COMPLETED=4`. The full
  fixture E2E was repeated with the installed executable rather than the dev
  build: `RESTORE_SOUND_E2E=PASS expected=0`, 4 fixture rows, 3 completed,
  silence on restore, and a fresh 262,144-byte completion with
  `SOUND=True`, `STAMPED=2026-10-20T10:00:00.0000000Z`, `AV_RAN=True`
  (the fixture's fixed Last-Modified rendered at full .NET precision).
  Live data was restored to 5 rows (4 completed, 1 paused) and the installed
  shell was restarted at 08:19.
- HELD OPEN: live Edge/Brave connector 0.5.3 verification (seeded ids, zero
  historical host calls, one call per fresh capture, File types exclusions)
  requires a full browser restart; the user paused that verification.

## 2026-10-27 - M35b browser-download history replay fix (connector 0.5.4 + shell gate)

- SYMPTOM: shortly after Gannet started, opening Edge or Brave queued and
  downloaded a long list of files the user had downloaded days earlier (VSCode
  setup, platform-tools, npcap, python, java, Qoder, nmap, ...). The rows
  matched the browser's download history, not anything new. The user's screen
  recording (`Recordings\20261027-0329-59.4102964.mp4`) showed 20+ such rows
  arriving in one burst while Gannet was idle.
- ROOT CAUSE: both profiles still ran connector **0.5.0**. Their
  `Secure Preferences` reported
  `service_worker_registration_info.version = "0.5.0"` and no local-extension
  storage existed, so the 0.5.1/0.5.3 `handledDownloadIds` guard was on disk but
  never loaded. 0.5.0 had no persistent id set and no `startTime` filter, so
  every worker start re-emitted `chrome.downloads.onCreated` for the entire
  history and each item became a capture. A plain extension Reload is not
  enough: an already-open Chromium profile can keep the old worker script cache
  until every browser process exits.
- DATA RECOVERY: the replay had grown the live store to 45 rows while the
  interrupted downloads were still retried on each shell start. The replay
  store was backed up to
  `%TEMP%\gannet-replay-corrupt-20261027-091627`; the live store and journals
  were restored from the known-good five-row backup
  `%TEMP%\gannet-sound-backup-20261027-085857` (4 completed, 1 paused).
- FIX (two independent layers):
  - Connector 0.5.4 (`extension/background.js`, `manifest.json`) labels each
    intake with `source`: browser takeover `"browser"` plus the real
    `DownloadItem.startTime` and `id`, toolbar `"action"`, context menu /
    content-script link `"link"`, media panel `"panel"`. A browser takeover can
    therefore be judged against its actual age instead of a reconnect guess.
  - Shell `CaptureService` owns the authoritative gate. A labelled browser
    capture is rejected when its start time is missing or older than 120 s
    (`browser-stale`). Explicit `link`/`action` captures and media batches
    bypass the gate. Because a pre-0.5.4 connector sends an unlabelled single
    capture, those are buffered for 1.5 s: more than three in that window
    (or more than six in 15 s) drops the whole pending burst and suppresses
    unlabelled singles for 60 s (`legacy-replay-suppressed`). Real explicit
    link clicks stay unaffected.
  - `Gannet.Host` forwards `source`, `browserStartedAt`, and
    `browserDownloadId` after validating them (source token, UTC round-trip
    timestamp, positive id), so the pipe contract stays canonical.
  - The shell shows one status-line notice for a dropped replay and points at
    the connector restart; it never opens a dialog for a rejected capture.
- DIAGNOSTICS: decisions append to `%LOCALAPPDATA%\Gannet\capture-guard.log`
  (`browser-accepted`, `browser-stale`, `explicit-accepted`,
  `legacy-accepted`, `legacy-suppressed`, `legacy-replay-suppressed`) with
  source, host, and file name only — never a full URL. The log rotates at
  256 KB.
- VERIFY:
  - `node --check` passes `background.js`, `takeover.js`, `media.js`. The VM
    connector test now asserts the fresh-browser payload carries
    `source=browser`, the item's `startTime`, and its download id:
    `FRESH_PAYLOAD={"source":"browser",...}`, `GUARD_TEST=PASS`.
  - `gannet-capture-replay-e2e.ps1` drives the real named pipe against the dev
    shell: `ROWS_BEFORE=5`, `ROWS_AFTER=5`, `BURST_SUPPRESSED=True`,
    `SUPPRESSION_HELD=True`, `STALE_REJECTED=True`, `FRESH_ACCEPTED=True`,
    `EXPLICIT_ACCEPTED=True`, `STORE_UNCHANGED=True`,
    `CAPTURE_REPLAY_E2E=PASS`.
  - `gannet-host-replay-e2e.ps1` drives native-messaging frames through the real
    host: `HOST_FRESH_ACCEPTED=True`, `HOST_STALE_REJECTED=True`,
    `HOST_LEGACY_FORWARDED=True`, `HOST_FRESH_STARTED_PRESENT=True`,
    `HOST_REPLAY_E2E=PASS`.
  - Regression set after the gate: Core suite 88/88; restore-sound
    `RESTORE_SOUND_E2E=PASS expected=0` (fresh completion still sounds);
    restore-state `RESTORE_STATE_E2E=PASS` (Error/Cancelled preserved, silence);
    failure-sound `FAILURE_SOUND_E2E=PASS` (`DownloadFailed` exactly once).
    Every run backs up and restores the live store and restarts the installed
    shell.
- LIMIT: connector 0.5.4 only becomes active after Edge/Brave fully exit
  (including background processes). Until then the shell's legacy burst gate
  is the protection: it drops the replay but also briefly delays genuine
  unlabelled captures. The gate is intentionally conservative — a burst of
  more than three distinct real downloads within 1.5 s through an old connector
  is suppressed and must be retried after the 60 s quiet period.


## 2026-10-27 - M35c Media size matches the file that is downloaded

- BUG: the media panel offered a 1080p Hotstar episode as "1.2 GB" while the
  actual download was 513.5 MB, and the queue built its progress total the
  same way. The MPD advertised `bandwidth=5265192` (peak), but the VBR
  segments averaged about 2.15 Mbps. A second error amplified it: DASH
  variants were sized from `HTMLVideoElement.duration`, so a 35 s ad manifest
  could be shown with the full-episode 31:25 duration. The screenshot with 12
  variants came from the full and ad manifests being listed together.
- FIX (Core): new `SegmentSizeProbe` measures segment headers. It uses HEAD,
  falls back to `GET Range: bytes=0-0` and reads the total from
  `Content-Range` when a token-protected CDN rejects HEAD with 403, and it
  treats a 206 without `Content-Range` as unknown instead of reporting the
  one-byte body. Tracks with up to 800 segments are enumerated exactly (8-way
  parallel, 25 s budget, failures filled from the observed average); larger
  tracks use a 24-point stratified sample. Byte-range HLS segments contribute
  their declared length without a request. `DashDownloader.PrepareAsync` and
  `HlsDownloader.PrepareAsync` both use it, so `plan.TotalBytes` is the sum of
  the bytes that will be written. The old bandwidth x duration estimate is
  kept only as a last resort when no header can be read.
- FIX (connector 0.5.5): `parseIsoDurationSeconds` reads the numeric MPD
  duration (falling back to `Period@duration`) and `parseDashManifest`
  returns it as `durationSec`. DASH sizes now use the manifest duration, never
  the page video element, so an ad cannot inherit the episode length. DASH and
  HLS segment-stream sizes are labelled `up to ...` because manifest bandwidth
  is a peak, not a promise. The panel does not send this estimate to the host;
  Gannet's queue total is the measured value.
- VERIFY: `SegmentSizeProbeTests` 3/3. A synthetic 24-segment DASH track with
  the first eight at 100 B and the last sixteen at 10,000 B asserts 160,900 B
  (first-eight sampling would have said 2,400 B); the same manifest with HEAD
  answered 403 proves the range-GET fallback; the HLS equivalent asserts
  160,800 B. Core suite 91/91. A headless Edge run of the real `media.js`
  rendered a `PT31M25.208S` MPD over a 35 s `<video>` as `up to 1.2 GB`,
  `31 min 25 sec`, sized from 1,885.208 s; `Period duration="PT1H2M3S"`
  rendered `1 hour(s) 2 min`. `node --check` passes `media.js`,
  `background.js`, and `takeover.js`.
- LIMIT: in the panel a segment-stream size remains an upper bound until the
  download starts; the queue total is measured. Exact enumeration costs one
  header request per segment (Hotstar 31:25 is about 472 segments, normally a
  few seconds at 8-way concurrency). Token expiry can make probing impossible;
  the queue then falls back to the manifest estimate.


## 2026-10-28 - M35d Media panel shows the measured download size before selection

- BUG: M35c made the queue total exact but left the panel showing `up to
  1.2 GB`, so the row the user clicked still promised a size the file never
  reached (513.5 MB). The user asked for the panel itself to show what will be
  downloaded, not a better upper bound.
- FIX (Core): `SegmentSizeProbe.MeasureAsync` takes an optional `budget`
  (default 25 s for real downloads, clamped 1-120 s) and the exact-enumeration
  path now probes a stratified sample first, then the remainder. Anything the
  budget cuts off is filled from the sample mean instead of the early-segment
  mean, so a 12 s panel budget still extrapolates from a representative
  spread of the whole track. `DashDownloader.PrepareAsync`/`ProbeAsync` and
  `HlsDownloader.PrepareAsync`/`ProbeAsync` thread `probeBudget` through;
  the larger HLS `ProbeAsync` overload is now `async`.
- FIX (host): new native-messaging `gannet-measure` handler. It builds its own
  `HttpClient` with the browser's cookies, user agent, and `Referer` (plus
  `Accept: */*`, since some CDNs key the range response on it), calls
  `DashDownloader.PrepareAsync`/`HlsDownloader.PrepareAsync` with a 12 s
  per-track budget and a 42 s total cap, and replies
  `{ok,totalBytes,quality,durationSec,error}`. Errors are generic and never
  echo the manifest URL. `BuildCookieHeader` rejects names containing header
  delimiters. The Host now references `Gannet.Core`; it previously did not.
- FIX (background, connector 0.5.6): `gannet-measure-media` resolves the
  request against the captured auth for that URL, dedupes in-flight requests
  per variant, caches successes for 10 minutes (64 entries), validates
  `url`/`stream`, and forwards to the host. Failures are not cached, so a
  transient network error retries on the next expand.
- FIX (media.js): expanding the menu queues a measurement for the top clear
  video representation of each DASH manifest (plus its best audio) and the top
  HLS video variant, at most two at a time. Rows render `size measuring...`
  immediately (expand re-scans rather than waiting for the first reply) and
  then `≈ 513.5 MB`; the `≈` marks a measured-but-probed value rather than an
  exact byte count. Lower variants are derived as
  `topBytes x rep.bandwidth / top.bandwidth` and keep the `≈`. Audio-only HLS
  rows keep the old `up to ...` label because they are not probed. On failure
  the size is omitted entirely rather than replaced by the manifest estimate;
  the queue still measures exactly when the download starts. The longest DASH
  manifest is the only one whose top row auto-checks and whose variants join
  "Download all", so a 35 s ad manifest no longer wins the default selection
  or the batch. Navigation clears measurement state behind an epoch guard so
  a late reply cannot label the next page's rows.
- VERIFY: `SegmentSizeProbeTests` 5/5, including two budget cases: a 200-segment
  DASH track with a stalled last segment resolves to 1,005,000 B in under
  2.5 s against a 1 s budget, and a 24-segment HLS track with a stalled last
  segment resolves to 120,000 B (23 answered + one filled from the 5,000 B
  sample mean). Core suite 91/91. Host stdio e2e
  (`gannet-host-measure-e2e.ps1` + local DASH/HLS origin):
  `HOST_MEASURE_E2E=PASS` - DASH 160,900 B, duration 96, HLS 160,800 B,
  cookie/UA/Referer forwarded, invalid URL and unknown stream rejected without
  leaking the URL. Headless Edge run of the real `media.js`: 37/37 checks,
  including `≈ 513.5 MB` for a measured 538,455,910 B full episode, the
  half-bandwidth `≈ 256.8 MB` row, `≈ 2.9 MB` for the ad manifest,
  `size measuring...` while in flight, longest-manifest-only auto-check,
  "Download all" excluding the ad manifest, and a failed probe dropping
  `size measuring...` without falling back to the peak-bandwidth bound.
  Connector VM regressions still pass: `GUARD_TEST=PASS`,
  `POLICY_TEST=PASS fails=0`, `TAKEOVER_TEST=PASS fails=0`.
- LIMIT: the panel number is a probe of the stream's segments at menu-open
  time, not a promise about a live edge that later grows; pauses/seek changes
  in a live stream can still shift the final size. Only the top representation
  is measured, so lower rows are bandwidth-scaled estimates and share its
  error. A probe needs the same token/cookies as playback, so a CDN that
  rejects both HEAD and a range GET leaves the row sizeless until download.


## 2026-10-28 - M36 FTP downloads on the segmented engine

- FEATURE: `ftp://` joins HTTP(S) as a first-class download protocol. The
  engine keeps its journal, dynamic segmentation, pause/resume, retry, quota,
  and UI behavior unchanged because the protocol dependency moved behind
  `IFileRangeSource` in `Gannet.Core.Engine.FileRangeSource`. `HttpFileRangeSource`
  preserves the old Range, status, and `Content-Range` checks; the new
  `FtpFileRangeSource` in `Engine.FtpProtocol` opens an inclusive range over a
  fresh FTP data connection.
- FIX (probe): `SegmentedDownloader.ProbeAsync` dispatches on scheme. FTP
  probes with `SIZE` for the exact length, `MDTM` for the journal's
  `LastModified`, and `REST 0` to learn whether ranged reads are available.
  Both protocols now build the plan through the same `BuildPlan`, so a
  no-`REST` FTP file becomes one segment and a `REST`-capable file uses the
  normal connection-count split.
- FIX (FTP client): `FtpControlConnection` supports anonymous and `USER`/`PASS`
  login, binary `TYPE I`, multiline reply parsing, passive `PASV`, an `EPSV`
  reply to `PASV` (GNU FTP answers `229 Extended Passive Mode (|||port|)`),
  and active `PORT` fallback when passive is refused or unreachable. Each
  segment logs in, sends `REST <offset>` when needed, opens the data channel,
  and sends `RETR <path>`; paths are percent-decoded and any `;type=` suffix is
  removed. When a server rejects `REST`, the resumed range replays from zero
  and discards the already-written prefix, which is slower but byte-correct.
  `FTP` URLs without credentials use `anonymous@`; explicit row credentials
  win over URL userinfo.
- FIX (shell): Add and Properties accept `ftp://`. `DownloadManager` turns
  `ftp://user:password@host/path` into `AuthUser`/`AuthPass` and stores the
  scrubbed URL, so credentials no longer appear in the grid, history,
  Properties, or downloads.json. The File Info probe passes the dialog's FTP
  credentials to the protocol client; FTP rows run through
  `FtpFileRangeSource`; a configured proxy is refused with a clear row error
  instead of silently bypassing it. CLI, clipboard monitoring, batch
  expansion, and saved logins accept FTP (saved logins strip an `ftp://`
  prefix like `http://`/`https://`). ZIP preview stays HTTP(S)-only.
- VERIFY: `FtpTestServer` is an in-process FTP stub with PASV/PORT/EPSV,
  `SIZE`/`MDTM`, optional `REST` refusal, and optional `SIZE` refusal.
  `FtpDownloadTests` 8/8 covers probe plus credential scrubbing, multi-segment
  hash equality, journal resume, no-`REST` prefix replay, active-mode
  fallback, EPSV parsing, credential precedence, and the missing-`SIZE`
  error; `SavedLoginTests` adds an FTP scheme/path case. Core suite 102/102.
  Manual live validation (tests removed afterward) passed an anonymous
  download from `ftp.gnu.org` and an authenticated probe of
  `test.rebex.net`.
- LIMIT: no FTPS/SFTP, no FTP-over-proxy, and no `SIZE` fallback (a server
  that refuses `SIZE` is reported as an error). Directory listing, Site
  Grabber crawling, `MLSD`, and an FTP `PASV` per-server toggle are not part
  of this increment.


## 2026-10-28 - M37 HTTP/2 preferred for range downloads

- FEATURE: `Gannet.Core.Engine.HttpProtocol` applies one HTTP version policy to
  every production client: `DefaultRequestVersion = HttpVersion.Version20`
  and `DefaultVersionPolicy = RequestVersionOrLower`. HTTPS origins that
  advertise h2 over ALPN now carry the probe and the concurrent range
  requests as multiplexed streams; HTTP/1.1-only origins, cleartext HTTP, and
  proxies that cannot tunnel h2 fall back without an error.
- FIX (handler): `HttpProtocol.Configure(SocketsHttpHandler)` sets
  `EnableMultipleHttp2Connections = true`. A server that advertises a stream
  limit below the configured connection count gets extra h2 connections rather
  than serializing segments behind one connection.
- FIX (call sites): `DownloadManager.BuildClient` (the probe, File Info,
  Properties redownload, ZIP preview, downloads, HLS/DASH, and browser media
  captures) and the native Host's `gannet-measure` client both configure their
  `HttpClient` through the helper. No request-level version branch was needed:
  Range and Content-Range semantics are identical on h1 and h2, and FTP is
  untouched.
- VERIFY: `HttpProtocolTests` 3/3 - client defaults are 2.0/OrLower, the
  handler flag is on, and a capture handler observes `Version=2.0` plus
  `VersionPolicy=RequestVersionOrLower` on the actual request. A new 4 MiB
  segmented-download test uses the configured client against the HTTP/1.1
  loopback server and completes byte-exact, proving fallback. Core suite
  106/106. Live check through `HttpProtocol.Configure` against an h2 origin:
  `version=2.0`, HTTP 204.
- LIMIT: no h2c (cleartext prior-knowledge h2); a plain HTTP/1.1 proxy still
  limits its own hop, and the client intentionally has no per-site
  HTTP-version toggle. Some CDN/edge combinations may answer on h1 even though
  they can speak h2; that is the negotiated fallback, not a failure.


## 2026-10-28 - Journal save survives a briefly locked destination

- BUG: the 1 GiB hard-kill/resume closure test intermittently aborted
  with `IOException: Unable to remove the file to be replaced` from
  `File.Replace` in `DownloadJournal.SaveCore`. The checkpoint data was
  intact; a real-time scanner or indexer was holding the destination
  journal for a moment without delete sharing while the resumed worker
  flushed its first completed segment. In the app that same race would
  fail an otherwise healthy download.
- FIX: `Publish` retries the `File.Replace`/`File.Move` swap only for
  `IOException`, up to six attempts with a 25, 50, 100, 200, 400 ms
  backoff (about 775 ms total). A missing temp file means the swap
  already completed, so that counts as success; non-transient exceptions
  still surface. The in-memory snapshot, write-through temp file, and
  15 s flush cadence are unchanged.
- VERIFY: `DownloadJournalTests.Save_Retries_WhenDestinationIsBrieflyLocked`
  holds the destination with `FileShare.Read` for 250 ms, then asserts the
  save completes, `Load` returns the new payload, and no `.tmp` file
  remains. The test passed 20/20 focused runs, and the full Core suite
  passed 107/107 (including the previously flaky hard-kill closure test).
- LIMIT: a destination locked for longer than the retry window still
  surfaces the error rather than silently dropping a checkpoint. The
  journal writer remains synchronous; there is no background queue.


## 2026-10-28 - M38 research: Site Grabber (planned in four chunks)

- OBSERVED (official IDM Grabber documentation, 2026): the Grabber is a
  four-step wizard. Step 1 sets the start page (http assumed when no scheme),
  project name, login, optional manual-login page and logout pages, and a
  project template. Step 2 sets the output folder (per-category, one category,
  or one folder), "use original relative subfolders", "convert links for
  offline browsing", overwrite vs `name_2`, and "add checked files to IDM".
  Step 3 filters explored pages: current-site levels and other-site levels,
  ignore popups, don't explore parent directories, explore all sites within
  the main domain, JavaScript evaluation, and include/exclude domain/path
  wildcards. Step 4 filters downloaded files: include/exclude masks
  (comma-separated, `*` wildcard, `<start page>` expression), this-site-only,
  hide duplicate name+size, download all matched immediately, path/domain
  include/exclude, and min/max size.
- OBSERVED (main dialog): toolbar Start/Stop Exploring, Check/Uncheck All,
  Start/Stop Downloading, Add checked files to the main list and queue,
  Update all, Schedule, Statistics; a site-structure tree plus a file list;
  per-file open/open-folder/properties/copy URL/referrer; shift-range checks.
  Saved projects appear under "Grabber projects" in the Categories tree with
  open/schedule/delete. The Grabber scheduler supports one-time
  explore / explore+download / download-checked, periodic synchronization with
  start/stop times and overwrite, after-actions, and only two download
  attempts per file. Grabber settings control explore/download concurrency,
  description-from-link-text, and IE-cache lookup.
- INFERRED (our design): the crawler is UI-neutral in `Gannet.Core.Grabber`,
  uses the same HTTP client policy as downloads, explores only HTTP(S) pages,
  treats `ftp://` links as files, and never writes payloads itself. HTML links
  are extracted by a small tolerant tokenizer (`href`, `src`, `srcset`,
  `poster`, `action`, `<base>`, CSS `url()`, entity decoding), because the
  project ships no third-party parser. Depth 0 means the start page itself;
  other-site pages use their own level counter. Robots.txt is honored by
  default for `Gannet-Grabber`, with an option to disable it. Files are probed
  with HEAD (Range-GET fallback) for size/type/time, deduped by canonical URL
  and optionally by name+size, and filtered by masks and size. Projects store
  definitions in settings.json and crawl results under
  `%LOCALAPPDATA%\Gannet\grabber\<id>.json`; checked files enter the normal
  `DownloadManager`, so segmentation, resume, queues, and duplicate policy
  stay identical.
- PLAN: M38a = Core project model, HTML link extractor, polite crawler,
  path mapping, and tests against an in-process multi-page site. M38b = wizard,
  project store, and Categories-rail project nodes. M38c = main action dialog,
  check/add/download, relative folders, and offline link rewriting.
  M38d = Grabber scheduler, statistics, and periodic synchronization.
- LIMIT (deferred from v1): JavaScript evaluation on pages, manual browser
  login capture, IE-cache lookup, custom templates, and thumbnail previews.
- VERIFY (M38a, 2026-10-28): the Core increment is implemented and the full
  suite passes 146/146 (107 prior + 39 new). `GrabberModels` holds the project
  definition, template presets, page/file/issue/result types; `GrabberPaths`
  maps site paths to safe relative names (original subfolders, reserved-name
  escaping, traversal neutralization, length clamp with extension kept, a
  stable eight-hex query suffix, `name_2` collision naming, and a
  `GetSafeFullPath` escape guard); `HtmlLinkExtractor` handles `href`, `src`,
  `srcset`, `poster`, `data`, form `action`, `<base>`, meta refresh, CSS
  `url()`, `<a download>`, entities, and drops script/data/mail/blob links.
  `GrabberCrawler` explores breadth first with separate current-site and
  other-site level counters (0 = start page only; other-site 0 = none),
  honours page include/exclude wildcards, `<start page>`, download URL masks,
  file include/exclude masks, min/max size, same-site filtering, optional
  name+size duplicate hiding (disabled with relative subfolders, as documented),
  robots.txt with longest-match Allow/Disallow, HEAD probing with a Range-GET
  fallback, content-disposition names, redirects, FTP links as unprobed files,
  cancellation, and page/file/issue progress. Tests use a raw TcpListener
  server bound to every IPv4 interface so 127.0.0.1 and 127.0.0.2 are
  distinct sites without DNS; the focused Grabber suite passed three
  consecutive runs and the full Core suite passed 146/146.
- LIMIT (M38a): pages are fetched sequentially (the concurrency setting bounds
  parallel file probes); form-login automation, proxy selection, and the Shell
  intake/store are M38b-d. A site that omits Content-Type on a probed file is
  treated as a file only when the URL is not page-shaped; HTML detection for
  unknown types sniffs the first 1 KiB. Robots.txt parsing covers the common
  User-agent/Allow/Disallow subset with `*` and `$`.
- ADJUST (M38b, 2026-10-29): the main action window moved into M38b so the
  shell increment covers the whole create → explore → check → add/download
  path. M38c keeps relative-subfolder mapping, offline link rewriting,
  overwrite / `name_2` collision naming, and the modeless Grabber window.
- VERIFY (M38b, 2026-10-29): `GrabberProjectStore` writes each project's crawl
  result to `%LOCALAPPDATA%\Gannet\grabber\<id>.json` via a temp file and move,
  regenerates unique project names, and deletes results with the project;
  definitions live in `AppSettings.GrabberProjects` in settings.json.
  `GrabberWizardDialog` implements the four documented steps: start page /
  project name / template / Basic-Digest credentials; output mode
  (per-category, one category, one folder) plus relative, offline, overwrite,
  and add-on-close options; current/other-site levels, subdomains, parents,
  robots.txt, page include/exclude masks; file include/exclude masks, URL
  masks, same-site, duplicate hiding, start-all, and a KB size range. Finish
  validates the URL, size range, folder, and category, then persists the
  project. The Categories rail renders a "Grabber Projects" header with
  indented project nodes, per-project download counts, and context menus
  (Open, Explore now, New, Delete); double-click opens a project and the
  overflow menu opens the wizard for a new one.
  `GrabberDialog` runs the Core crawler with Start/Stop, check/uncheck all
  (with shift-range), Update all (keeps checks), Add checked to the main list
  (deferred) or Download checked (starts), statistics, the explored-page tree,
  the file list (type, size, local path), and copy URL / copy local path.
  Results and check marks save on close/explore; the project's
  add-checked-on-close option is honored once per session. Rows added this way
  carry `SourceProject`, which is persisted with the download and drives the
  "G" filter, the Grabber header count, and the per-project counts after a
  restart.
- VERIFY (M38b smoke): `--smoke-grabber-report` (with optional
  `--smoke-grabber-dir`) captured all four wizard steps and the main Grabber
  window. The synthetic result round-tripped through the store (3 pages, 4
  files, 3 checked, 1 issue), the dialog loaded it (4 rows, 1 tree root), and
  the temporary result was deleted. The captures exposed two layout defects —
  the Browse button clipped on step 2 and the stock TreeViewItem foreground
  nearly black on the dark canvas — both fixed (the folder row is now a
  three-column grid; the item style sets the secondary text brush). The full
  Core suite passed 146/146.
- LIMIT (M38b): checked files are saved flat in the chosen folder (a page
  `docs/guide.html` becomes `guide.html`; `LocalPath` subfolders are applied in
  M38c). `OverwriteExisting` is stored but not yet honored, and the manager's
  collision name is `name (1).ext` rather than the wizard's `index_2.html`
  example; both are reconciled in M38c. The Grabber window is modal for now,
  and the scheduler remains M38d.
- VERIFY (M38c, 2026-10-29): `GrabberOfflineRewriter` is the dependency-free
  offline converter. It resolves every URL against the first `<base href>` (then
  neutralizes the base), rewrites `a/area/link href`, `img/script/iframe/frame/
  source/embed src`, `img data-src/data-original`, `srcset/data-srcset`,
  `video/audio src/poster`, `object data`, GET `form action`, image-input `src`,
  `meta refresh` URLs, and CSS `url()` values. A URL is rewritten only when its
  fragment-free absolute form is in the downloaded-target map; mapped URLs
  become percent-encoded paths relative to the saved page, fragments survive,
  and unmapped links are left absolute. `RewriteFile` round-trips Latin-1 bytes
  so UTF-8 content stays byte-identical, and inserts a `gannet-offline` marker
  into `<head>` after a conversion; a marked page is skipped on later passes
  because generated flat-layout links would otherwise resolve against a
  different URL and be repointed to the wrong local file. `GrabberTargetPlanner`
  preserves the crawler's relative subfolders under the project/folder/category
  root, applies `name_2.ext` collisions (also when the name is at the length
  limit), and in overwrite mode keeps the exact path. `DownloadRow.AllowOverwrite`
  is persisted and skips probe-time uniquification; `AddPendingRow`/the add APIs
  gained `allowExistingTarget`. `GrabberOfflineService` maps completed
  `SourceProject` rows under the project root and rewrites its HTML pages after a
  debounced completion edge (1.5 s) in `MainWindow`. Grabber project windows use
  `Show()` (one per project, re-open activates, close refreshes the rail).
- VERIFY (M38c smoke): the extended `--smoke-grabber-report` run asserted
  relative placement (`docs/guide.html` → `<root>\docs\guide.html`), `_2`
  collision naming against a real existing file, overwrite placement, a real
  index-page rewrite (`href="guide.html"` → `href="docs/guide.html"`, the
  unmapped image left alone), idempotence on a second pass, and the modeless
  open path (a modal `ShowDialog` would have blocked the smoke). All assertions
  were true; the wizard and dialog captures remained intact. The full Core
  suite passed 160/160 (13 rewriter tests, including the marker/idempotence
  case, plus the long-name collision test).
- LIMIT (M38c): only HTML pages are converted; linked `.css` files are not
  rewritten, and JavaScript-generated URLs are untouched. A page is converted
  once per project: the `gannet-offline` marker makes later passes skip it, so
  files downloaded after that page was converted are not linked into it. Offline
  conversion is best-effort (a locked page is retried on the next completion).
  The Grabber scheduler remains M38d.
- VERIFY (M38d, 2026-10-29): `GrabberSchedule` stores a one-time local
  `yyyy-MM-dd HH:mm` start or a periodic `HH:mm` start, optional stop, weekday
  mask, and repeat period. A periodic stop earlier than the start crosses
  midnight; without a stop the run ends at midnight. A periodic action is
  always explore+download (explore-only is promoted), and periodic runs report
  `OverwriteExisting = true`. `ScheduleLastRun` persists across restarts and
  guards both modes (one-time never repeats; periodic waits out its period).
  `GrabberSync` records per-URL remote size, ETag, and Last-Modified in
  `%LOCALAPPDATA%\Gannet\grabber\<id>.sync.json`. A periodic pass always
  downloads a missing local file or a file with unknown remote size, compares
  size/ETag/Last-Modified when a stamp exists, and otherwise compares the local
  size and seeds the stamp. `GrabberScheduler` is a 1-second dispatcher loop:
  it skips a project while its dialog is exploring or its rows are
  probing/running/queued, crawls headlessly through the Core crawler, hands
  checked files to `DownloadManager`, reuses an open stopped project window,
  and disables that window's action buttons until the run ends. A run settles,
  waits 10 seconds, then runs the after-action through the same
  `RunAfterActionCore` as queue scheduling; a manual "Stop scheduled run"
  suppresses the after-action, while a stop-time stop does not. The schedule
  dialog exposes one-time vs periodic, the three actions, start date/time, stop
  time, weekday mask, repeat period, and after-action (hangup stays
  unsupported). The one-time start date is a validated `yyyy-MM-dd` mono input
  instead of a stock calendar control, matching the app's dark theme; the
  dialog sizes to its content up to the work area, so periodic options do not
  hide below the fold. Rail context menus gained Schedule and Stop scheduled
  run; the project window gained Schedule. Statistics was already delivered
  with the M38b dialog.
- VERIFY (M38d smoke): the extended `--smoke-grabber-report` run asserted the
  dialog commit paths for one-time and periodic schedules (including forced
  overwrite), due/not-due evaluation, unchanged/changed/missing change
  detection, first-pass row-path reuse without a stamp (no `name_2` duplicate),
  `DownloadChecked` filtering, manifest round-trip, and manifest deletion with
  the project. It also captured the schedule dialog. No live network scheduled
  run is attempted. The full Core suite passed 180/180 (19 focused schedule and
  sync tests).
- LIMIT (M38d): scheduled projects run only while Gannet is running; there is no
  Windows service, and a one-time start missed while the app was closed runs
  late (until its stop window passes) rather than being replayed at boot.
  Grabber downloads use `DownloadManager`, so they inherit its retry policy
  instead of the reference's fixed two attempts per file. Change detection
  trusts the crawler's probe metadata; a server without ETag/Last-Modified and
  an unchanged size is treated as unchanged. A cross-midnight periodic window
  is not newly started after midnight when the weekday mask excludes the new
  day (an already active run still stops at its stop time). Schedule times are
  local wall-clock values; a daylight-saving or manual clock change can delay
  or skip a start. Modem hangup remains a no-op.

## 2026-10-29 - M39: resumable HLS/DASH streams

- VERIFY (M39): a caller-supplied work directory makes HLS/DASH runs resumable.
  `StreamWorkStore` writes every init/segment part through a `.tmp` file and an
  atomic move, so an existing part is always complete; `signature.txt` pins the
  directory to one parsed plan (media/MPD path, representation ids, segment
  counts, init and first/last segment paths; query strings are excluded so
  signed CDN URLs can rotate). A changed signature clears stale parts. Both
  downloaders seed their progress from the surviving parts and skip every part
  that already exists. `DownloadManager` derives one stable directory per row
  (`%LOCALAPPDATA%\Gannet\streams\stream-<journal-guid>`) and passes it to both
  downloaders. Pause and transient failures keep the directory; completion,
  Cancel, Remove, and Redownload delete it. Removing a running/probing row sets
  `DiscardStreamWorkOnFinish`, so the active run deletes its own directory when
  it settles instead of racing the cleanup. HLS/DASH rows now report
  `CanResume = true`; youtube/ytdl stay non-resumable because yt-dlp owns its
  own partial files.
- VERIFY (M39 tests): Core 182/182. New interrupt-and-resume tests use a route
  server with GET hit counts and a per-path delay: an HLS run is cancelled after
  one part, re-prepared like a restart, then resumed; an equivalent DASH run
  uses the real fMP4 fixtures. Both assert byte-identical output, unchanged hit
  counts for parts that existed, and a deleted work directory after success.
  Shell smoke (`--smoke-stream-report ... --smoke-stream-mode
  pause|resume|cancel|remove`, harness `--serve-hls --slow-ms`) on 24 x 64 KiB
  segments: pause retained 8 parts (524,288 B) and left the target absent; after
  killing the process, a fresh process restored state Paused and resumed to
  1,572,864 B with a matching SHA-256, while the server log showed exactly one
  GET per segment (two HEAD probes each); cancel and remove both left zero
  `streams\stream-*` directories and no target.
- LIMIT (M39): resume trusts the parts already on disk; there is no checksum or
  ETag/If-Range revalidation, so a segment whose bytes changed under the same
  URL and plan shape would be reused. The signature compares shape and the
  first/last segment paths, not every segment URL, so an interior URL rewrite
  with an unchanged count and boundaries is not detected. A killed process
  intentionally leaves its work directory for the next start; if the row is
  lost from downloads.json, that directory has no janitor. Work directories are
  plain files (no encryption), and DRM-protected streams still fail before any
  parts are written. Only completed parts of a paused run are retained; the
  in-flight segment's temp file is discarded on cancellation and re-fetched.

## 2026-10-30 - subtitle tracks in the media panel

- VERIFY (subtitles): the connector renders DASH text AdaptationSets and HLS
  `#EXT-X-MEDIA:TYPE=SUBTITLES` renditions as their own rows. Each DASH row
  carries its representation id through `DashTextId` (host payload, named pipe,
  `DownloadRow`, `downloads.json`, duplicate matching), so a subtitle row and a
  video row that share the manifest URL are distinct downloads. HLS subtitle
  playlists are advertised and saved as `.vtt` instead of `.m3u8`.
  `TextTrackDownloader` fetches sidecar text directly, merges HLS VTT segments
  behind one `WEBVTT` header, renumbers SRT cues, merges TTML documents, and
  decrypts AES-128 HLS subtitle segments; fragmented-MP4 text tracks
  (stpp/wvtt/tx3g) are parsed out of `moof`/`trun` samples. Output is UTF-8
  without a BOM, written through a `.part` file, and capped at 32 MiB per
  fetched part. `DownloadManager` routes a DASH row with `DashTextId` or an HLS
  row whose extension/description marks it as text before the media path, so a
  subtitle never triggers a video download.
- VERIFY (subtitle tests): Core 191/191 with nine text-track tests: text
  AdaptationSet parsing, text-only manifests, DASH sidecar VTT, HLS VTT merge,
  AES-128 HLS subtitles, TTML document merge, fragmented-MP4 wvtt/stpp sample
  extraction, and tfhd default/base-offset handling. Shell E2E
  (`--smoke-dash-text` against a local MPD with v720/a128/sub-en) reported
  `STATES=5|3`, `FILE_BYTES=0|57`, `DASH_TEXT_IDS=|sub-en`, and the text id in
  the store; the written VTT was byte-identical to the served sidecar and no
  `.part` remained, while the dummy video bytes failed at the mux step as
  expected. Live media-panel runs on 2026-10-30 produced the same 57-byte DASH
  VTT and a 53-byte HLS VTT in `Completed` state; the DASH row persisted its
  text id.
- LIMIT (subtitles): text tracks are fetched in one pass and are not resumable;
  pause/restart refetches the whole track. There is no checksum or size
  revalidation. MP4 text extraction uses the first `mdhd` timescale;
  explicit `base_data_offset`, `default-base-is-moof`, and tfhd default
  duration/size are honored, but styling/position boxes are dropped (wvtt
  `payl` text only), and TTML is saved as merged XML rather than converted to
  VTT. DRM-protected text representations are rejected by the media path.
  Sidecars are independent rows, not attached to their video row, and
  `Download all` includes every subtitle of the longest DASH manifest and each
  HLS subtitle rendition. The connector change needs a browser restart to load.
- VERIFY (YouTube captions): YouTube caption rows carry the player's timedtext
  URL (`/api/timedtext`, usually with `fmt=vtt`), but a direct GET returns HTTP
  200 with a zero-byte `text/html` body. `DownloadManager` now sends only those
  timedtext rows through yt-dlp (`--skip-download --write-subs
  --write-auto-subs --sub-langs <lang> --sub-format vtt`), then moves the
  produced `.vtt` into the planned target through `.part`; plain `<track>` or
  sidecar URLs on a YouTube page keep the ordinary file path. The language is
  read from the `lang`/`tlang` query and defaults to `en`. A real app-level run
  through the `Gannet.Capture` pipe on `Me at the zoo` on 2026-10-30 completed
  the 240p MP4 at 533,932 bytes (SHA-256 `12499E5A...148D75`) and the English
  VTT at 440 bytes / 6 cues with a `WEBVTT` header (SHA-256
  `5C7FCF32...C392EC71`), with no `.part` or temp subtitle directories left;
  the live profile was restored byte-for-byte afterward.
- VERIFY (YouTube panel): a real Chromium run with the unpacked connector
  loaded the watch page and the panel reported 5 rows: 240p and 144p video, the
  128 kbps M4A audio, and English and German VTT captions. Clicking the 240p
  row, then reopening the panel and clicking the English subtitle row, sent
  each item through the real native host; both completed with the same
  533,932-byte MP4 and 440-byte / 6-cue VTT hashes above, no `.part` files, and
  the live 28-row store was restored afterward.
- VERIFY (YouTube Download all): one click on the panel's `Download all`
  queued exactly four rows and excluded the 144p variant: the 240p MP4
  (533,932 bytes, same SHA-256), the audio row saved as `Me at the zoo.mp3`
  (120,621 bytes, ID3 header, SHA-256 `0661FDD5...27F8E800`), and both VTT
  captions (English 440 bytes / 6 cues, same SHA-256; German 339 bytes /
  4 cues, SHA-256 `7611678E...4F6E50D1`). All four completed with no `.part`
  or temp subtitle directories, and the live 28-row store was restored
  byte-for-byte afterward.
- VERIFY (YouTube audio): the panel's audio row was labeled M4A while the
  yt-dlp path requested an MP3 transcode and wrote `Me at the zoo.mp3`. The
  audio branch now asks yt-dlp for `--audio-format m4a` and uses an `.m4a`
  target, and the connector names the row `title.m4a`, so the label and the
  saved file agree. The rebuilt installer passed `--smoke-install`, and the
  installed Release build then saved `Me at the zoo.m4a` at 282,709 bytes with
  an `ftypM4A` header (SHA-256 `439BBC20...E13429A0`), State=Completed, no
  `.part`; the live 28-row store was restored afterward.
- LIMIT (YouTube captions): the row needs `yt-dlp.exe`; private, region-locked,
  or DRM tracks surface yt-dlp's last stderr line; progress is a single
  completion edge with no byte meter. Only the known YouTube timedtext hosts
  are intercepted, and the connector change still needs a browser reload.
- VERIFY (installer tools): `packaging/build-installer.ps1` now stages
  `yt-dlp.exe` and `ffmpeg.exe` from `publish_out/` into `app/` before zipping
  the payload, writes `THIRD-PARTY-NOTICES.txt` (yt-dlp Unlicense; FFmpeg
  GPLv3), and fails the build if either tool is missing. This keeps a clean
  install self-sufficient instead of relying on the `publish_out` fallback.
  The rebuilt artifact (`payload.zip` 184 MB, `SetupGannet.exe` 338 MB) embedded
  both tools plus the notices; `SetupGannet.exe --smoke-install` reported
  `INSTALL-OK`, and the installed Release build then passed the same
  `Gannet.Capture` YouTube run from its own `app\yt-dlp.exe`/`app\ffmpeg.exe`:
  533,932-byte MP4 and 440-byte / 6-cue VTT with the same SHA-256 values, no
  `.part` or temp directories, 28-row live store unchanged by the installer.

## 2026-10-30 - Google Drive warning-page takeover and probe filename

- OBSERVED: a large shared Drive file opens a "Google Drive can't scan this
  file for viruses" interstitial. The modern page is a GET form whose action is
  `https://drive.usercontent.google.com/download` with hidden `id`, `export`,
  `confirm`, `uuid`, `at`, and `authuser` fields; older pages use
  `drive.google.com/uc?export=download&id=...` (sometimes POST) or a plain
  anchor. The filename is in `.uc-name-size a`; the warning text repeats it in
  `.uc-warning-subcaption`. Chrome starts its own download from that submit,
  and the response is often an extensionless `application/octet-stream`.
- PLAN (connector 0.5.7): `takeover.js` recognizes those forms/anchors,
  intercepts the "Download anyway" click and the form `submit` event, copies
  every successful field, forces `export=download&confirm=t`, and sends the
  canonical `drive.usercontent.google.com/download?...` URL as a forced
  capture with the page Referer and the `.uc-name-size` name. On host failure
  it posts `gannet-fallback` and submits the original form. `background.js`
  polls an opaque download for up to 1.5 s so `Content-Disposition` can supply
  the name/MIME, treats Drive `/uc` and `/download` URLs as files after the
  normal site/address exclusions, and derives `kind` from the capture name
  before the URL.
- PLAN (Core/Shell): `SegmentedDownloader.ProbeAsync` reads
  `Content-Disposition` (`filename*` then `filename`), strips any path, rejects
  invalid Windows characters, and stores it as `DownloadJournalData.FileName`.
  `DownloadManager.ApplyProbeFileName` renames a row only when the capture name
  is a generic placeholder (`download`, `uc`, `file`, optional ` (n)`, with no
  extension or `.bin`); a real capture name always wins.
- VERIFY (fixture): Playwright against the unpacked extension on synthetic
  warning pages passed the modern GET form, the legacy POST form, the anchor
  variant, and the host-failure fallback. Successful takeovers produced the
  canonical URL, the exact `.zip` name, `kind=archive`, and no browser
  download; the fallback left a normal `fallback-drive.zip` browser download.
  An opaque Drive URL with no content script produced a capture named
  `download` (the expected shell-rename case).
- VERIFY (shell): `gannet-drive-shell-e2e.js` started the built shell, sent a
  browser-labelled capture named `download` over `Gannet.Capture`, and the row
  completed as
  `...\gannet-drive-shell-save\drive-shell-name.zip` (State 3) with the file
  present. The script restored `settings.json` and `downloads.json`
  byte-for-byte and removed its save directory; the test journal was deleted.
- VERIFY (regressions): Core 193/193 (including the two new
  Content-Disposition probe tests), connector takeover 11/11, capture policy
  18/18, download guard PASS, and `node --check` on all four connector scripts.
- LIMIT: name extraction needs the standard `.uc-name-size`/warning markup; a
  page-script submit that bypasses DOM events still falls through to
  `downloads.onCreated`, where the capture name may be `download` and the shell
  depends on `Content-Disposition` (an absent or malformed header leaves the
  placeholder). The form's `uuid`/`at` pair is copied verbatim and may expire
  with the page; a stale page or signed-out session falls back to the browser.
  The connector change needs an extension reload, and an already-open Chromium
  profile may need a full browser restart to replace the old worker.

## 2026-10-30 - Progress dialog keeps Pause visible when narrowed or crowded

- BUG: the Download Progress window used a fixed seven-row Auto grid at
  600x400 with no minimum size. The action row was right-aligned, so Pause
  (leftmost) slid under the left edge as the window narrowed; with eight
  connection chips wrapping, the action row also fell below the client area.
  Live reproduction at 300x400 placed Pause at x=710 while the window left
  edge was x=784, leaving only Stop/Hide/Cancel reachable.
- FIX: `DownloadProgressDialog.xaml` now puts the transfer details in a
  vertical `ScrollViewer` and moves the four-button bar into a separate fixed
  row with a top separator. The window defaults to 600x440 with
  `MinWidth=420`/`MinHeight=360`, so the bar stays inside the client area
  while details scroll, including the eight-chip wrap.
- VERIFY: Shell Debug build green with 0 errors; `dialogs_smoke.py` still
  reports `DIALOG_SMOKE=PASS`. Its new layout probe checks widths
  600/560/520/480/440/420 and reports `PAUSE_INSIDE=True` at every width
  (`PROGRESS_LAYOUT_W=420 PAUSE_X=38.0 PAUSE_Y=361.0 CLIENT=420x440`), with
  `progress-420.png` and `progress-480.png` visually reviewed. The rebuilt
  installer passed `--smoke-install` (`INSTALL-OK`), and the installed shell
  kept Pause/Stop/Hide/Cancel inside a 420x360 window during a live
  eight-connection 1 GB transfer; the default 600x440 frame showed all eight
  chips plus the action bar without scrolling.
- NOTE: the layout probe runs only under `--smoke-dialogs-report`; normal
  launches pay no cost. Reducing the height scrolls the details instead of
  hiding the action bar.

## 2026-10-31 - YouTube "Requested format is not available" fixed

- BUG: real media-panel YouTube rows failed with
  `ERROR: [youtube] <id>: Requested format is not available. Use
  --list-formats for a list of available formats` (seven rows: watch pages,
  Shorts, and a 2160p request), while older videos like `jNQXAC9IVRw` kept
  working. Verbose runs with the bundled yt-dlp 2026.10.21 exposed the cause:
  `YouTube extraction without a JS runtime has been deprecated, and some
  formats may be missing` - on some videos that leaves zero downloadable
  formats, so the app's `bv*+ba/b` selector matches nothing. Stale captured
  account cookies aggravated it (`The provided YouTube account cookies are no
  longer valid. They have likely been rotated in the browser`), and re-running
  the app's exact command later succeeded, confirming the zero-format response
  is transient on top of the missing runtime.
- FIX (tooling): `publish_out\yt-dlp.exe` updated 2026.10.21 -> 2026.10.26
  (SHA-256 `f5389d36...d6d177a7d` verified against the release's
  `SHA2-256SUMS`; 23,575,744 bytes) and copied into the installed app folder,
  which `ResolveYtDlpPath` prefers.
- FIX (Shell, `DownloadManager`): a new `ResolveJsRuntimeArg` finds `deno.exe`
  or `node.exe` on PATH and passes `--js-runtimes node` when only Node.js is
  present (deno is yt-dlp's default, so it needs no flag). The video run was
  refactored into a local `RunAttemptAsync` with a retry ladder: when the first
  attempt fails and its stderr contains the rotated-cookies warning or the
  format-unavailable error, the same extraction is retried once anonymously
  (without `--cookies`) before the row is failed with yt-dlp's last stderr
  line. The subtitle path passes the same JS-runtime flag.
- VERIFY: the installed app (old Shell code + the 2026.10.26 binary) completed
  the previously failing `uYnHi42lHpw` Short at 1080p through a
  `Gannet.Capture` pipe capture: 9,040,806 bytes, `ftypisom` header, SHA-256
  `763AA839...09425ED4`, State=Completed, no `.part`; the test row was removed
  surgically and the user's 30-row store (including the seven failed rows
  ready for Retry) was untouched.
- LIMIT: the installed Shell still runs the pre-retry code until the next
  installer build, so retrying the seven failed rows relies on the newer
  yt-dlp binary alone (proven sufficient for this failure). The repo's
  installer rebuild was deferred on purpose: the working tree currently holds
  the user's in-progress UI work (MainWindow.xaml, QueueScheduler,
  ScheduleGrid.cs, ...), and the `dist\SetupGannet.exe` built at 11:14 embeds
  it, so it must not be smoke-installed or shipped until that work is
  committed. The JS-runtime flag and cookie-stale retry land with that build.

## 2026-10-31 - progress dialog: monotonic percent, stream aggregation, single bar

- BUG (backward progress): during fragmented/estimated downloads the displayed
  total fluctuated (286 KB -> 4.5 MB -> 10.5 MB -> 7.5 MB), so the percentage
  walked backward (44.6% -> 38.9% -> 33.3%).
- BUG (stream overwrite): a job that streams video then audio reported each
  file's own counter, so Size/Transferred/Average overwrote with the audio
  stream's ~700 KB right before completion and only showed the merged ~8.7 MB
  on the complete dialog.
- BUG (layout): the 7 px `OverallBar` duplicated the segment chart for stream
  rows (which draw one aggregate bar); the percent readout had no right
  padding; and the 600x440 progress window was replaced by a 540x316 complete
  window, so the frame shrank on completion.
- FIX (models, `DownloadRow`): `NoteProgress` grew an `estimate` flag and a
  monotonic `_percentFloor` - the percentage (`PercentText`, `Percent`, the
  bar) can never move backward; the floor resets only when a run genuinely
  restarts from zero (fresh start/retry/redownload report zero over a previous
  report, while resumes report seeded bytes). Estimated totals display with a
  `~` prefix and jitter below max(64 KB, 1%) is absorbed instead of wobbling
  the denominator. A `PhaseText`/`NotePhase` stage label was added; terminal
  states clear it.
- FIX (yt-dlp handler): per-file reports are folded into a carried
  accumulator (`carriedBytes + streamBytes`, `carriedBytes + streamTotal`), so
  a video->audio job reports one cumulative monotonic pair; the active stream
  is labelled `Downloading video (1/2)`, `Downloading audio (2/2)`,
  `Downloading audio` (audio-only rows), or `Merging streams...` on
  `[Merger]`/`[ExtractAudio]` lines.
- FIX (dialog): the thin duplicate bar is gone - the segment chart is the
  single unified bar, and stream rows get one aggregate fill animated with a
  220 ms ease-out `DoubleAnimation` (the commanded width is tracked because
  the local `Width` property does not reflect a held animation). The percent
  readout gained 16 px right padding and `Typography.NumeralAlignment=Tabular`
  (as do all numeric fields), and a phase line appears under the status.
  `DownloadCompleteDialog` now opens at the progress window's exact 600x440
  frame (same min sizes), so the transition no longer jumps.
- VERIFY: Shell Release build green (0 errors); the built-in
  `--smoke-dialogs-report` run against a local delayed server reported
  `PROGRESS_SHOWN=True`, `PROGRESS_PERCENT=100.0%`, `PROGRESS_BARS=2`
  (unified background + animated fill, no duplicate bar),
  `COMPLETE_SHOWN=True` with `COMPLETE_SIZE=6291456`, `PAUSE_INSIDE=True` at
  every probe width, `CANCEL_DELETE_REMOVED=True`, `DONE=1`; progress and
  complete PNGs visually reviewed (single bar, padded percent, identical
  frame). The mid-animation capture shows the fill gliding (220 ms), which is
  the requested smooth tick animation.


- FEAT (Shell, FF-0006 - download matrix + weekly schedule canvas):
  the download row is now a rigid five-track grid (`*`/88/88/160/118 with
  MinWidth 240 on the identity) so the status badge, payload size and timeline
  never shift between rows. Size and percent are right-aligned with
  `Typography.NumeralAlignment=Tabular`; the timeline keeps a 16px gutter and
  both `TimelineText` and the error pill trim with `CharacterEllipsis`, with
  the error pill capped at 144px (text 136px) and full-text tooltips.
- FEAT (Shell): the All/Unfinished/Finished status filter moved from the top
  bar into the 48px download sub-header, left of Sort. The footer reports
  `Ready` when idle or `N running · N queued` while transferring, and the view
  count badge collapses when the view is unfiltered.
- FEAT (Shell): queue transport buttons use a 28x28 `MicroButtonStyle`
  (6px corner, Surface3 hover) and queue rail rows rise to 40px while library
  categories stay 32px.
- FEAT (Shell): the scheduler button now toggles an in-canvas 7-day x 24-hour
  `ScheduleGrid` (64px time gutter, 48px hour rows, current-time line) instead
  of always opening the scheduler dialog. The clock button still opens the
  dialog, and the queue context menu keeps "Schedule...". Blocks are drawn from
  real settings: queue `StartTime`/`StopTime`/`IsPeriodic`/`PeriodMinutes`,
  Grabber `ScheduleMode`/`ScheduleStart`/`ScheduleStop`/`ScheduleDays`, with
  waiting-file counts and action labels. Overnight windows are split at
  midnight and clipped to the visible week. The legend shows only the global
  `Settings.SpeedLimitKbPerSec` cap - no per-queue bandwidth is drawn.
- VERIFY: Release build green (0 errors/0 warnings) and the Core suite green
  (232 tests, up from 223 - nine new `ScheduleTimelineTests`). A deterministic
  static audit of the shipped XAML/C# asserts 81 checks (tracks, alignment,
  ellipsis, style dimensions, schedule wiring, block source data, no fabricated
  caps) with 0 failures. UI Automation captures the live matrix (row column X
  coordinates recorded per row) and the schedule canvas (toggle, week steppers,
  block click), with PNG screenshots in `.featureforge/evidence/FF-0006/`.
  FIX (Shell): the week-start/Monday normalization and the midnight
  splitting + week clipping of schedule windows moved into
  `Gannet.Core.Schedules.ScheduleTimeline` (then `Gannet.Core.Scheduling`; the scheduler merged into one module on 2026-12-02), so the canvas, the queue scheduler,
  and the unit tests all reason about one implementation
  (`WeekStartFor`/`AddScheduleSegments` now delegate to it).

## 2026-11-02 - FF-0007 download start/pause/resume event sounds

- FEAT (Core, `SoundSettings`): the sound-event set grows from four to seven -
  `DownloadStarted`, `DownloadPaused`, `DownloadResumed` join the existing
  `DownloadComplete`, `DownloadFailed`, `QueueStarted`, `QueueStopped`. All
  three new events default to disabled, accept the same custom `.wav` path with
  the default system sound as fallback, and are additive properties so existing
  `settings.json` files deserialize unchanged.
- FEAT (Shell, Options -> Sounds): the list now renders all seven rows
  (Height 224) with Browse/Play/Default per row; preview falls back to the
  event's own configured file and then to the default system sound, matching
  the playback path.
- FEAT (Shell, `MainWindow.ObserveRunSoundTransitions`): start/pause/resume
  are derived centrally on the 1 s refresh tick from the last stable
  per-download state, so a resume never fires the start cue and each event
  type plays at most once per tick. Pause is suppressed entirely for shutdown,
  delete and overwrite (non-persisted `DownloadRow.SuppressPauseSound` plus
  `_shuttingDown`); stop/cancel already had no sound.
- VERIFY: Release solution build green (0 errors; 3 pre-existing `CA1416`
  warnings in `DashMuxer`) and the Core suite green (235 tests, up from 232 -
  three new `SoundSettingsTests` covering defaults, JSON round-trip and legacy
  JSON compatibility).
- VERIFY (runtime): the built-in `--smoke-event-sound-report` run against a
  local delayed 8 MiB server reported `FAILURE=OK`, `START_COUNT=3`,
  `PAUSE_COUNT=1`, `RESUME_COUNT=2`, `COMPLETE_COUNT=2`, `FAIL_COUNT=0`,
  `PAUSE_AFTER_CANCEL=1`, `PAUSE_AFTER_DELETE=1`, `C_REMOVED=True`; the
  restore fixture reported `ROWS=3`, `COMPLETED_ROWS=2`, `SOUND_EVENTS=0`
  (no cue on startup/restore); and the settings smoke reported
  `SOUND_EVENT_ROWS=7` with IDs `DownloadComplete|DownloadFailed|DownloadStarted|DownloadPaused|DownloadResumed|QueueStarted|QueueStopped`.
  Live `downloads.json`/`settings.json` were backed up before each run and
  restored byte-for-byte afterwards.

## 2026-11-03 - FF-0008 resume validation and ignore-modification-time option

- FEAT (Core, `ResumeGuard`): journal-backed resumes now pass through one pure
  decision function. A changed total size or a changed pair of non-empty ETags
  always returns `Restart`; a Last-Modified-only change returns `Restart` unless
  the caller opts out; a journal that needed ranges but whose probe lost range
  support returns `Restart`. Missing validators are not treated as a change, so
  servers that omit ETag/Last-Modified still resume normally.
- FEAT (Shell, `DownloadManager.LaunchJournal`): a journal-backed run probes the
  server once, applies `ResumeGuard`, and also requires the partial file to
  cover every range the journal marks written. `Restart` deletes the partial
  file and journal and downloads from zero using the probe already in hand (no
  second probe); `Continue` reuses the saved journal and byte offsets. The row
  records the applied `LastResumeDecision` for diagnostics.
- FEAT (Shell, Options -> Downloads): new checkbox "Ignore file modification
  time changes when resuming", backed by the additive
  `AppSettings.IgnoreModificationTimeOnResume` field (default false, so legacy
  `settings.json` files load unchanged). The setting is copied through
  `ApplySettings` on Save and takes effect on the next resume.
- TEST: `ResumeGuardTests` adds a 16-case matrix covering size, ETag,
  Last-Modified with both option values, absent validators, and lost range
  support. Red-before-green was confirmed against the unimplemented guard.
- VERIFY: Release solution build green (0 errors) and the Core suite green
  (251 tests, up from 235 - 16 new `ResumeGuardTests`).
- VERIFY (runtime): a scripted smoke restored three Paused rows from a seeded
  `downloads.json` and two half-complete journals against a local delayed 8 MiB
  server. With the option off the changed-mtime row reported
  `DECISION=Restart`, issued one probe and eight range GETs starting at byte 0,
  and finished byte-exact; with the option on the same shape reported
  `DECISION=Continue`, issued one probe and only four GETs starting at 4 MiB;
  the no-journal row reported `DECISION=None`, issued one probe, and finished
  byte-exact. A legacy settings file loaded false, toggling the real dialog
  checkbox and saving through `ApplySettings` reloaded true. Live
  `downloads.json`/`settings.json` were backed up before the run and restored
  byte-for-byte afterwards.

## 2026-11-03 - FF-0009 strict IDM command-line contract

- FEAT (Core, `IdmCliArgs`): the slash-flag parser now validates instead of
  accepting every token. Only `/d` (download URL) and `/s` (start queue) are
  standalone commands; `/a`, `/h`, `/n`, `/q`, `/f`, and `/p` require `/d` and
  are rejected alone. A value-taking switch followed by another switch reports
  a missing value, and any unrecognized single-slash switch is rejected.
  `Errors` carries the ordered messages and `IsValid` is `Errors.Count == 0`;
  `--smoke-*` harness arguments stay outside the slash namespace and are
  ignored.
- FEAT (Shell, `App.OnStartup`): an invalid slash-flag command line writes one
  timestamped line to `%LOCALAPPDATA%\Gannet\cli-errors.log`, calls
  `Shutdown(2)`, and returns before `base.OnStartup` creates the shell window,
  before the single-instance mutex, and before any pipe signal, so a malformed
  launch neither opens a window nor activates a running instance. A log write
  failure is swallowed so the exit code is always 2.
- FEAT (Shell, `MainWindow.HandleCliCommand`): `/q` now watches a deferred
  `/a` row, so `/d URL /a /s /q` starts the lane and exits after the row
  completes. `/h` remains accepted and inert.
- FIX (Shell, `DownloadManager.StartQueue`): starting a lane now pumps its
  deferred rows. Previously `EnqueueDeferred` never opened the limiter, so a
  queue containing only deferred work was marked active and never ran; a bare
  `/s` on a restored queued row hit the same path.
- TEST: `IdmCliArgsTests` grows from 8 to 12 cases: dependent flags without
  `/d`, missing values, unknown switches with `--smoke-*` isolation, and valid
  `/d` + `/h`.
- VERIFY: Release solution build green (0 warnings, 0 errors) and the Core
  suite green (255 tests, 4 new). The runtime smoke
  (`.featureforge/evidence/FF-0009/run-cli-contract-smoke.ps1`) passed all 21
  assertions against a local range-capable harness: invalid `/p` and `/x`
  exited 2 with no window and no signal to the running instance and logged the
  expected lines; `/d /p /f /n /q` and the same run with `/h` both exited 0
  with byte-exact payloads; `/a /s /q` exited 0 after completing the deferred
  row; `/a` alone stayed alive with state `Queued`, queue `General`, and no
  target file; a bare `/s` on the restored row completed it byte-exact. Live
  `downloads.json`, `settings.json`, and the running installed shell were
  backed up and restored around the run.
- LIMIT: `/h` no longer hangs up a dial-up connection by design (there is no
  dial-up connection to hang up); it is parsed for compatibility only. The
  runtime smoke uses a loopback HTTP server, so FTP CLI rows share the parser
  but are not re-exercised here.
## 2026-11-03 - FF-0010 Torrent file listing without a torrent engine

- CONTEXT: row 28 of the reference capability table - a `.torrent` file can be
  opened and its contents listed before download; there is no torrent engine in
  the reference either, so the listing is metadata-only. Gannet follows
  exactly that scope: parse bencode, show the file inventory, nothing else.
- NOT IMPLEMENTED (by design): tracker or peer communication, DHT, payload
  download, magnet URI resolution, piece hashing, Torrent category default
  (spec section 7 defers it until the reference is observed). No BitTorrent
  code exists in Gannet; `TorrentPreview` is a container reader, not a client.
- IN THE BUILD: `Gannet.Core.Engine.TorrentPreview.Parse(byte[])` strictly
  decodes bencode (4 MiB input cap, 64-level nesting cap, 50,000-file cap,
  100,000 container items); rejects non-dictionary roots, duplicate keys,
  leading-zero integers, negative lengths, truncated values, path-traversal
  components, separators/NUL inside path components, and input above the cap;
  and sums file lengths with checked 64-bit arithmetic.
  `TorrentPreview.FetchAsync` reads the remote `.torrent` once (full GET, never
  a Range requirement) under the same cap and surfaces HTTP failures as a
  failed result, never an exception. `TorrentPreview.IsPreviewable(httpTarget,
  totalSize)` is the single gating predicate used by the File Info Preview
  button.
- UI: `TorrentPreviewDialog` (read-only themed DataGrid Path/Size) shows the
  info name, single- vs multi-file kind, human-readable total size, optional
  comment/created-by/creation-date/announce, and a footer stating that only
  the `.torrent` metadata was read and no tracker contact, peer connection, or
  content download occurred. The File Info Preview button enables for
  `.torrent` names on http/https within the cap; a `.torrent` above the cap
  stays disabled. Completed rows whose target is an existing `.torrent` gain
  **View torrent contents** in the context menu.
- VERIFY: `TorrentPreviewTests` covers single-file, multi-file, optional
  metadata, a malformed matrix, the caps, fetch failure and fetch/parse
  equivalence, and the gating predicate (Core 272/272, Release build green at
  0 warnings / 0 errors). The loopback smoke
  (`.featureforge/evidence/FF-0010/final/run-torrent-smoke.ps1`) passed all 37
  assertions over three fixtures: a valid multi-file `.torrent` (HEAD probe +
  one full GET, report lines `NAME=bundle`, `PATHS=docs/readme.txt|data/blob.bin`,
  `SIZES=123|4567`, `TOTAL_SIZE=4690`, `ROWS=0`), a malformed one
  (`PREVIEW_AVAILABLE=False` with the parser's reason), and a 4 MiB + 1 byte
  oversize one (preview disabled before any body is read), plus the
  completed-row smoke proving the menu appears only for existing `.torrent`
  targets on completed rows, that every local read outcome (valid / malformed /
  missing / non-.torrent / oversize) produces a status message rather than a
  crash, and that no download row is created. The dialog screenshots show the
  full Path/Size listing with the no-engine footer. Live live app data was
  backed up and restored around the run.
- LIMIT: no Torrent category default, no piece-hash display, no Shell test
  project; UI paths are proven by the runtime smokes, not unit tests. The
  `--smoke-torrent-*` harness flags extend the existing `--smoke-*` namespace
  only.

## 2026-11-06 - FF-0018: read-only FTP listing + scheduler correctness

- OBSERVED: IDM's Site Grabber takes a start page of protocol HTTP, HTTPS or FTP
  and can crawl a whole site including FTP trees. Our implementation takes the
  owner-approved reduced scope: one read-only directory listing per ftp:// start.
- PLAN (approved, supersedes the earlier recursive-crawl note):
  Gannet.Core.Engine.FtpListing carries a pure parser (`FtpListingParser`, MLSD
  facts plus Unix and Windows/IIS LIST, malformed lines as issues, 5000-entry
  and 8 KiB-line caps) and `FtpListingClient` over the existing
  `FtpControlConnection`/`FtpDataChannel`, MLSD first and LIST only on 500/502/504.
  `GrabberCrawler.NormalizeStartUrl` accepts ftp (http and https unchanged, other
  schemes still rejected) and `CrawlAsync` branches to `FtpListingCrawl`: one
  listing, one directory page, file candidates with the existing file/URL masks
  and size range. Directories are never followed; symlinks never download; an
  unreadable listing is an issue, not an empty success.
- PLAN (scheduler): `ResumeAfterQuotaDayRoll` delegates to
  `Gannet.Core.Engine.QuotaResumePolicy.ShouldResumeOnWindowRoll`, which requires a
  tracked, present, still-paused row that is neither ManualPause nor IsHeld and
  only when the quota freed. `PersistedDownload.ManualPause` (additive) is
  restored by `OnLoaded` only for Paused rows.
- SEAM: `--smoke-grabber-ftp-report/--smoke-grabber-ftp-url/--smoke-grabber-ftp-dir/
  --smoke-grabber-ftp-log` runs the real Grabber against the harness fixture
  `--ftp-serve-dir <dir>` (MLSD/LIST/RETR over real files, per-command log),
  checks one file, starts its download, and reports `LISTING_MODE`,
  `DIRECTORIES`, `FILES`, `SELECTED`, `ROW_STATE`, `ROW_BYTES`, `FILE_BYTES`,
  `BYTES_MATCH`, `MLSD_COMMANDS`, `LIST_COMMANDS`, `RETR_COMMANDS`,
  `DIRECTORY_LISTED_ONE`, `RECURSIVE` and `RESULT`. Zero recursion is proven from
  the fixture command log: only the start directory is ever listed.
- SEAM: `--smoke-quota-roll-report <path>` seeds one quota-paused, one ManualPause
  and one held row in an active queue lane, rolls the quota window and reports
  each row's state plus `PERSISTED_MANUAL_PAUSE` from `DownloadStore.Load`.
- SEAM: `--smoke-restore-states-report <path>` seeds one Completed, one
  Cancelled, one Error and one zero-byte Error row; the next launch reports
  `STORE_ROWS`, `RESTORED_ROWS`, `COMPLETED`, `CANCELLED`, `ERROR`, `DEADEND`,
  `ERROR_TEXT`, `DEADEND_TEXT`, `SOUND_EVENTS`, `SOUND_NAMES` and `RESULT`.
- VERIFY: LIST-mode smoke `LISTING_MODE=LIST`, `DIRECTORIES=2`, `FILES=2`,
  `SELECTED=data.bin`, `ROW_STATE=3`, `ROW_BYTES=1026`, `FILE_BYTES=1026`,
  `BYTES_MATCH=True`, `MLSD_COMMANDS=1`, `LIST_COMMANDS=1`, `RETR_COMMANDS=1`,
  `RECURSIVE=False`, `RESULT=pass`. Restore smoke `STORE_ROWS=4`,
  `RESTORED_ROWS=4`, `COMPLETED=3`, `CANCELLED=4`, `ERROR=5`, `DEADEND=5`,
  `ERROR_TEXT=seeded failure: restore must keep this text`, `SOUND_EVENTS=0`,
  `RESULT=pass`. Quota roll: `QUOTA_ROW` resumed, `MANUAL_ROW=2` and
  `HELD_ROW=2` stayed paused, `PERSISTED_MANUAL_PAUSE=True`. Core suite
  454/454 with the 12 FTP-listing, 9 quota-policy and 4 new GrabberSync cases.
- LIMIT: no recursive FTP mirroring; no FTPS/SFTP; a server without SIZE is
  still refused for downloads; h2c (cleartext prior knowledge HTTP/2) is
  unsupported and documented, because .NET SocketsHttpHandler cannot negotiate
  it and enabling it would replace the download client's HTTP stack; no
  per-site HTTP-version toggle. Shell paths are proven by runtime smokes, since
  there is no Shell test project.

## 2026-11-06 - deferred and unsupported gaps (explicit register)

- REGISTER: the following gaps are documented as deferred or unsupported by
  design. None of them is claimed done anywhere, and none is a known defect.
- update feed: no public release feed exists; `UpdateFeedUrl` is empty by
  default and the owner sets it at publish time. The checker performs one
  plain-HTTPS GET with no telemetry.
- h2c (cleartext prior-knowledge HTTP/2): unsupported. .NET's
  SocketsHttpHandler cannot negotiate it (prior knowledge is TLS-only and the
  handler models no cleartext upgrade), and enabling it would replace the
  download client's HTTP stack.
- FTPS/SFTP: unsupported; plain `ftp://` only.
- recursive FTP mirroring: out of scope by the owner's decision; the Site
  Grabber's ftp:// start lists one read-only directory and never follows
  child directories.
- FTP-crawl injection into HTTP pages: the crawler never inventing FTP
  candidates from HTML text.
- per-site HTTP-version toggle: unsupported; the version policy is global.
- right-to-left (RTL) layouts: unaddressed. All surfaces and the
  `FormattedText` call sites in ScheduleGrid/TrackingText/MainWindow hardcode
  FlowDirection.LeftToRight, so no RTL language is offered.
- secondary dialog bodies and error wording: remain English (the i18n scope
  covers the primary surfaces only).
- locale-specific number/date/currency formatting: not applied; values use
  invariant culture.
- Torrent category default save directory: not added.
