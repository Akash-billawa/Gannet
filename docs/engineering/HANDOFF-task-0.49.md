# HANDOFF - TASK 0.49: Feature F8/B4 - Network adapter binding VPN guard (spec pages 6/7/8/19/20/24)

Date: 2026-11-15 - Executor: OpenCode (Gemini-driven loop; Feature F8 of the Spec-Complete Feature-by-Feature Implementation Loop; TASK 0.48 ACCEPTED 2026-11-15T12:31Z) - Status: implementation + live verification complete; **awaiting Gemini re-acceptance. Release NOT GO.**

Restrictions honored: `--test-mode` + disposable profiles only; no production-profile launch or write; no Git operations; no installer rebuild/run; protected orphan aria2 PIDs **21064 / 28728 / 23384** untouched (re-verified alive); all fixture/tracker/seeder processes stopped at task end; `netstat` clean. Suite **1030/1030** (+9 task pins); build **0 warnings / 0 errors** incl. Installer; goldens unchanged.

Requirement (Gemini roadmap, TASK 0.49): Feature F8 of the spec-complete loop, end-to-end (unit + live), with evidence to `docs/engineering/evidence/task-0.49-2026-11-15/`.

## 1. What was delivered, honestly

### Implementation (Phases 1-3)
- **Core `NetworkAdapterInspector.cs` (new):** `INetworkAdapterInspector` seam + `SystemNetworkAdapterInspector`. Production enumeration: `NetworkInterface.GetAllNetworkInterfaces()`, keep Up adapters with usable unicast addresses (link-local 169.254.*/fe80:: and loopback excluded; dead Up-less pseudo-interfaces skipped). **Test-only override file** `<profile>\network-adapters-override.json`, consulted **only** when `ProfileRoot.TestModeEnabled` — DeskPet live verification drives a synthetic VPN through real host interface IPs while the host's real NICs are untouched (and production launches ignore the file, so a forged NIC cannot hide a binding in production).
- **Core `TorrentNetworkAdapterGuard.cs` (new):** pure resolution with three cases:
  - **A** bound adapter present & Up & holds the stored IP → allow, effective IP = stored IP (no audit);
  - **B** present & Up, IP changed → allow, re-resolve to the adapter's current primary unicast in the same address family (audit `adapter-guard: re-resolved '<name>' <old> -> <new>`);
  - **C** missing / not Up / no usable unicast → **block**, exact message `"Adapter not found"`, audit `adapter-guard-blocked: Adapter not found (<reason>)`.
  Detection order: stored adapter Id (case-insensitive) → stored adapter Name → active adapter owning the configured IP (raw-IP binding path). Never throws.
- **Settings trio:** `BoundNetworkAdapterId` / `BoundNetworkAdapterName` persisted alongside raw-IP `BindInterface` (golden factory default Off untouched; existing persisted settings round-trip unchanged). F1 restart detector, Reset catalog, `TorrentSettingsResets` and section reset all cover the trio.
- **Engine-start guard (`SharedAria2Engine.StartEngineAsync`):** executes before any spawn. On block: audits the reason and throws `InvalidOperationException("Adapter not found")`; aria2c is never spawned; the BT job does not start (spec's "blocked engine start logs adapter-guard-blocked"). On re-resolution: audits it and passes the resolved effective IP to the option builder.
- **Option builder:** `Build(settings, effectiveInterfaceOverride = null)` — the resolved effective IP wins over the persisted raw `BindInterface` for the `--interface=<ip>` flag.
- **Shell UI (`SettingsDialog.xaml` / `.xaml.cs`):** `TorrentNetworkAdapterCombo` (AutomationId `TorrentNetworkAdapterCombo`) lists `Off (Any network adapter)` + every usable adapter `Name (ip)`; a currently-bound-but-missing adapter gets its own synthetic entry "Name (ip) - Adapter not found". `TorrentAdapterNotFoundText` amber banner (AutomationId `TorrentAdapterNotFoundText` / AutomationProperties.Name exactly `Adapter not found`). Populated on dialog construction + re-seeded by every Reset flow; `ReadTorrentWorking` preserves the identity fields; the individual Reset on the bind row clears **all three** bound fields together; the banner re-evaluates live from the working copy.
- **Unit pins (+9; suite 1030/1030):** unbound default; held-IP allow; multi-address adapter choice; VPN re-resolution (same family, audit verified); missing-adapter block; down-adapter block; raw-IP legacy path; F1-detector integration; Reset trio cleared together.

### Live verification - run-2 disposable `41a1f2c49f014926b3dca2eae46d6408` (`gannet-task-0.49-f8-run2-2026-11-15`)
Fixture infra relaunched + verified before each leg (HTTP 41802, tracker 18999, v1 seeder 6977). The synthetic VPN was bound to REAL host interface IPs (Wi-Fi 192.168.1.8 in TEST A, then re-IP'd to vEthernet 172.31.0.1 for TEST C) so `--interface=<ip>` is a meaningful argument on this host.

**TEST A PASS** — Bound "WireGuard VPN (192.168.1.8)"; F1 restart audits `oldPid=39588 newPid=30124 resumed=1 reattached=0`; spawn args contain `--interface=192.168.1.8`; RPC `aria2.getGlobalOption` returns `interface = 192.168.1.8`; BT job resumed through the restart.
**TEST B PASS** — App closed; override rewritten `IsUp: false`; relaunch: audit `adapter-guard-blocked: Adapter not found (adapter 'WireGuard VPN' present but not Up)`; **zero aria2c child spawned**; UIA readback of the banner via `bring_into_view` + screenshots (`gannet-0.49-testB-*.png`); engine start blocked exactly as spec §"block start with Adapter not found".
**TEST C PASS** — App closed; override rewritten `IsUp: true`, IP `172.31.0.1`; relaunch: audit `adapter-guard: re-resolved 'WireGuard VPN' 192.168.1.8 -> 172.31.0.1`; spawn `pid 13168 --interface=172.31.0.1`; RPC `interface = 172.31.0.1`; banner not shown (binding healthy).
**TEST D PASS** — Settings → Reset bind row: combo returns to "Off (Any network adapter)" (screenshot `gannet-0.49-testD-after-reset.png`); banner UIA-find returns no match; F1 bar re-lit; clicked "Restart engine to apply": audit `oldPid=13168 newPid=29188 resumed=0 reattached=1`; spawn args contain **no** `--interface=`; RPC `interface = ""` (empty); persisted `BoundNetworkAdapterId` / `BoundNetworkAdapterName` / `BindInterface` all empty.
**TEST E PASS** — harness retired; `netstat` clean; persisted binding off-path; production `%LOCALAPPDATA%\Gannet` **13/17 byte-identical**; sentinel absent; markers NONE (incl. `WireGuard VPN`, `network-adapters-override`); orphans 21064/28728/23384 re-verified alive; `dist\SetupGannet.exe` untouched (358,108,663 B mtime 2026-11-12); all 7 evidence PNGs valid; suite 1030/1030; build 0/0; no Git operations.

### Environment incidents (honest)
- **Run-1 abandoned and documented (not reused):** first disposable profile `350c489fdc8347119fd733e9bae93f0f` seeded the synthetic VPN at `10.8.0.2` — an address that does not exist on the host — so `--interface=10.8.0.2` made aria2c exit code 1 and the restart logged `spawn-failed=aria2 engine exited during startup with code 1`. Run-1's profile holds stale bound settings and is never reused; run-2 maps the synthetic adapter onto real host IPs.
- The DeskPet `toggle`/`select` actions trigger the WPF dialog's mnemonics (page flips to File Types & Rules); combos driven by click-to-expand + ListItem click, CheckBoxes by raw clicks (the reliable path throughout this loop).
- The bind-row Reset click reported outcome `unchanged`, but the screenshot shows the combo reset to Off and the banner gone; the leg was verified visually + by UIA (a perceptual-hash false negative), not by the tool's outcome flag.
- F1 restart with payloads in flight uses the existing persist-then-restart flow; the job is checkpointed and reattached (gid reassigned). No AT-11 scope is crossed.

## 2. Release readiness (final)
- Suite **1030/1030**; build 0/0; production 13/17; sentinels NONE; markers NONE; orphans untouched; installer untouched; evidence PNGs valid.
- v1 NOT GO (gates: AT-01 production install awaits explicit owner authorization; AT-15 v1.1 not started by policy).

## 3. Feature inventory status (Spec-Complete loop)
Done: **F1** (0.42), **F2** (0.43), **F3** (0.44), **F4** (0.45), **F5** (0.46), **F6** (0.47), **F7** (0.48), **F8** (this task). Remaining: **F9** B1 (5 Presets + Line-Speed + Seeder-preset separate-ask), **F10** B2 (8 per-torrent overrides + 3-state UI + Bulk Edit), **F11** B3 (speed schedule + alternate-speed toggle), **F12** B6 (Stalled state + Retry), **F13** B7 (tracker file import + tier display), **F14** B8 (.aria2 cleanup + 3-choice delete), **F15** B9 (diagnostics copy) — v1/v1.1; **F16-F21** — v2.

## 4. For the reviewer (Gemini)
Claims to re-accept: TEST A (bind → restart → `--interface=192.168.1.8` + RPC readback + resume), TEST B (down → blocked pre-spawn + exact audit + zero child + banner UIA/screenshot), TEST C (re-IP → re-resolution + spawn/RPC readback), TEST D (Reset → combo Off + banner hidden + F1 restart without flag + RPC empty + persisted trio-empty), TEST E (production 13/17 + markers/sentinel/orphans/installer + PNG validity), the run-1 abandonment (documented honestly, not reused), and the full release-gate restatement. No production data touched; no installer executed; all verifications disposable/`--test-mode`/loopback only.
