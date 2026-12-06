# TASK 0.49 (Feature F8/B4, spec pages 6/7/8/19/20/24 — "Network Adapter Binding VPN Guard") - evidence (2026-11-15)

Release stays **NOT GO**. All verification ran inside disposable `--test-mode --test-profile` profiles against loopback fixture infrastructure only (fixture HTTP 127.0.0.1:41802, tracker 18999, v1 seeder 6977). No production profile launched or written. Protected orphans 21064 / 28728 / 23384 never touched (re-verified alive). No Git operations. `dist\SetupGannet.exe` untouched (358,108,663 B, mtime 2026-11-12). Suite **1030/1030**; build **0 warnings / 0 errors** incl. Installer.

## What shipped

- **Core `NetworkAdapterInspector.cs` (new)** — `INetworkAdapterInspector`, `SystemNetworkAdapterInspector` (test-mode-gated override read from `<profile>\network-adapters-override.json` via `ProfileRoot.TestModeEnabled`; production launches ignore it — an attacker cannot hide a binding behind a fake NIC), `NetworkAdapterInfo` record. `Discover()` excludes link-local 169.254.*/fe80:: and loopback, requires Up OR (Up with ≥1 usable unicast address); non-Up adapters with no addresses are skipped.
- **Core `TorrentNetworkAdapterGuard.cs` (new)** — `AdapterResolutionResult`, `TorrentNetworkAdapterGuard.Resolve(boundId, boundName, boundIp, inspector?)`:
  - **Case A** — bound adapter present & Up & still holds the chosen IP → allowed, `EffectiveIpAddress` = that IP (no audit line; the F1 restart flow proceeds silently).
  - **Case B** — present & Up but IP changed (e.g., VPN reconnect) → allowed, re-resolved to the adapter's current primary unicast address of the same address family, audited as `adapter-guard: re-resolved '<name>' <old> -> <new>`.
  - **Case C** — missing / not Up / no usable unicast IP → **blocked**, `ErrorMessage = "Adapter not found"`, audited as `adapter-guard-blocked: Adapter not found (<reason>)`.
  - Detection order: adapter Id (case-insensitive) → adapter Name (case-insensitive) → active adapter that owns the raw configured IP (legacy raw-IP `BindInterface` path).
  - Pure, deterministic, never throws.
- **Settings trio** — `BoundNetworkAdapterId` / `BoundNetworkAdapterName` added alongside the historically-preserved raw-IP `BindInterface` (golden default Off untouched; existing persisted settings round-trip unchanged).
- **F1 restart detector** — `TorrentEngineRestartDetector` Engine-restart keys and Reset map now cover both new keys; `TorrentSettingsCatalog` new-snapshot spec entries added; `TorrentSettingsResets` section reset covers both.
- **`TorrentEngineStartupOptions.Build(settings, effectiveInterfaceOverride = null)`** — the resolved effective IP wins over the persisted raw `BindInterface` string when producing `--interface=<ip>`.
- **`SharedAria2Engine.StartEngineAsync`** — engine-start guard block: resolves the binding BEFORE spawning; on block → audits the exact reason and throws `InvalidOperationException("Adapter not found")` (aria2c never spawns); on re-resolution → audits the re-resolution and passes the resolved IP to `Build`.
- **Shell UI** — `SettingsDialog` gains `TorrentNetworkAdapterCombo` (AutomationId `TorrentNetworkAdapterCombo`, bound above the legacy raw-IP box) + `TorrentAdapterNotFoundText` banner (AutomationId `TorrentAdapterNotFoundText`/`TorrentAdapterNotFoundText` automation name "Adapter not found", amber, Collapsed by default); combo lists Off + real adapters (test-mode override); missing bound adapters get a visible synthetic entry "… - Adapter not found"; `PopulateNetworkAdapterCombo` / `SelectAdapterComboForWorking` / `RefreshAdapterNotFoundBanner` keep working copy, banner and UI in sync live; individual Reset (`BindInterface`) clears all three bound fields together; `ReadTorrentWorking` preserves the identity fields through every control-driven read.
- **Unit pins (+9; suite 1030/1030)** — `TorrentNetworkAdapterGuardTests`: unbound default; matching-IP allow; multi-address adapter chooses the stored IP; VPN reconnect re-resolution (same family); missing adapter blocks with exact "Adapter not found"; down adapter blocks; raw-IP-only binding binds the active adapter owning it; F1-detector integration (the trio are engine-restart keys; detector flips on binding); Reset clears all three bound fields together.

## Phase 4 - live verification (disposable run-2 `41a1f2c49f014926b3dca2eae46d6408`)
Fixture infra relaunched + verified (HTTP 41802, tracker 18999, v1 seeder 6977). Synthetic VPN adapter override (test-only hook) in the profile: `WireGuard VPN` mapped to REAL host interface IPs so the spawned engine's `--interface=<ip>` is meaningful.

**TEST A - Bind → engine restart → interface bound — PASS.**
Hybrid v1+v2 BT payload job submitted (midnight-completed payload; job resumed through the restart). Settings → Torrents → Bind to network adapter = "WireGuard VPN (192.168.1.8)"; F1 "Restart engine to apply" clicked; audit: `engine-restart: oldPid=39588 newPid=30124 resumed=1 reattached=0`; spawn args contain `--interface=192.168.1.8`; RPC `aria2.getGlobalOption` returns `interface = 192.168.1.8`; job resumed (gid reassigned, State=1 → re-reattached on relaunch).

**TEST B - Adapter down → engine start blocked "Adapter not found" — PASS.**
App closed; override rewritten with `vpn-wg0` `IsUp: false`; relaunch: audit `adapter-guard-blocked: Adapter not found (adapter 'WireGuard VPN' present but not Up)`; **zero aria2c child spawned**; Settings → Torrents shows the exact amber banner (UIA readback of `TorrentAdapterNotFoundText` via `bring_into_view`; screenshot evidence `gannet-0.49-testB-banner*.png` incl. banner4 region capture and `gannet-0.49-testB-zoom.png`); the BT payload job did not run; audit carries no post-launch `engine-restart: spawn` line after the block.

**TEST C - VPN reconnect re-IP → re-resolution — PASS.**
App closed; override rewritten with `vpn-wg0` `IsUp: true`, `UnicastAddresses: ["172.31.0.1"]` (vEthernet Default Switch — a REAL host interface IP); relaunch: audit `adapter-guard: re-resolved 'WireGuard VPN' 192.168.1.8 -> 172.31.0.1`; engine spawn pid 13168 with `--interface=172.31.0.1`; RPC `interface = 172.31.0.1`; the banner was not shown (binding healthy).

**TEST D - Reset → Off → engine spawns without interface — PASS.**
Settings → Reset on the bind row: combo returns to "Off (Any network adapter)" (screenshot `gannet-0.49-testD-after-reset.png`); banner collapses (UIA find on `aid:TorrentAdapterNotFoundText` — no match); the F1 "Restart engine to apply" bar re-lit (staged empty binding vs engine baseline); clicked it: audit `engine-restart: oldPid=13168 newPid=29188 resumed=0 reattached=1`; spawn args contain **no `--interface=`** flag; RPC `interface = ""` (empty); persisted `BoundNetworkAdapterId`/`BoundNetworkAdapterName`/`BindInterface` **all empty** after the F1 flow persisted-then-restarted; settings-store working copy re-syncs on reopen.

**TEST E - Test-harness cleanup & production integrity - PASS.**
Disposable app closed; fixture HTTP/tracker/seeder stopped; `netstat` clean (no residual test listeners); protected orphans 21064/28728/23384 re-verified alive; persisted run-2 settings now carry the cleared binding (off-path); production `%LOCALAPPDATA%\Gannet`: **13/17 byte-identical** vs `task023-prod-baseline.json`; `test-run.json` sentinel absent; marker scan (`SECRET_TOKEN_037`, fixture names, profile hash, `network-adapters-override`, `WireGuard VPN`) **NONE**; `dist\SetupGannet.exe` untouched (358,108,663 B mtime 2026-11-12); all 7 evidence PNGs carry valid `89 50 4E 47` magic; suite 1030/1030; build 0/0; no Git operations.

## Environment incidents (honest)
- **Run-1 abandoned (documented, not reused):** the first disposable profile `350c489fdc8347119fd733e9bae93f0f` seeded the synthetic VPN at `10.8.0.2`, an address that does NOT exist on the host. aria2c `--interface=10.8.0.2` exits code 1, so the F1 restart landed `engine-restart: oldPid=32840 newPid=none ... spawn-failed=aria2 engine exited during startup with code 1`. The run-1 profile is not reused; run-2 maps the synthetic adapter onto real host interface IPs (Wi-Fi 192.168.1.8, vEthernet 172.31.0.1) so the spawn argument is meaningful on this host.
- The DeskPet `toggle`/`select` actions on WPF controls triggered the dialog's mnemonics (page flip); combos were driven by click-to-expand + ListItem click, and checkboxes by raw clicks (reliable path throughout the loop).
- The Reset click reported an `unchanged` outcome, but the screenshot shows the combo flip to "Off (Any network adapter)" and the banner collapsed — a perceptual-hash false negative; behaviour verified visually and by UIA, not by the outcome flag alone.
- The engine-restart event for TEST A reported `resumed=1 reattached=0` because aria2 had already checkpointed the payload bitfield; ordering of global-option application vs restart is unchanged by F8.
- Persisted `file-allocation`/settings unchanged through the interactive session; the BT payload job finished run-2 at State=2 before cleanup.

## AT-11 status after TASK 0.49
Unchanged (Live 0.38 / Engine-restart 0.42 / New-torrents 0.43 / Storage 0.44 — PASS/VERIFIED). F8 touches the engine-restart scope only through the F1 flow and the pre-spawn guard.

## Release impact
NOT GO (gates unchanged: AT-01 production install awaits owner authorization; AT-15 v1.1 not started).
