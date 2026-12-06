# HANDOFF - TASK 0.46: Feature F5/A5 - Fixed-port router-forwarding helper + working Copy button (spec pages 2, 4, 7, 8, 17)

Date: 2026-11-15 - Executor: OpenCode (Gemini-driven loop; Feature F5 of the Spec-Complete Feature-by-Feature Implementation Loop; TASK 0.45 ACCEPTED) - Status: implementation + live verification complete; **awaiting Gemini re-acceptance. Release NOT GO.**

Restrictions honored: `--test-mode` + disposable profile `553665291b2547dea729db7dd17d05c5` (`gannet-task-0.46-f5-run1-2026-11-15`) only; no production-profile launch or write; no Git operations; no installer rebuild/run; protected orphan aria2 PIDs **21064 / 28728 / 23384** untouched (re-verified alive); all fixture/tracker/seeder processes stopped at task end; `netstat` clean. Suite **991/991**; build **0 warnings / 0 errors** incl. Installer.

Requirement (Gemini roadmap, TASK 0.46): Feature F5 of the spec-complete loop, end-to-end (unit + live), with evidence to `docs/engineering/evidence/task-0.46-2026-11-15/`.

## 1. What was delivered, honestly

### Implementation (Phases 1-4)
- **Core `TorrentPortForwardingHelper.cs` (new):** `FormatFixedPortForwardingNote(int tcp, int udp)` -> exact spec string `"Forward TCP {t} and UDP {u} on your router"` with aria2-range clamping (1024..65535); `TryFormatFixedPortForwardingNote(string? tcpText, string? udpText, int fallbackTcp, int fallbackUdp)` (garbage/empty/null side falls back to the clamped last-valid value; never throws); `IsFixedPortMode(TorrentPortMode)`; `ClampPort` public.
- **Shell UI:** `TorrentFixedPortForwardPanel` / `TorrentFixedPortForwardText` / `TorrentFixedPortForwardCopyButton` per spec IDs; panel `Collapsed` in Range, `Visible` in Fixed (bound to `PortModeCombo.SelectedIndex == 1`); TextBlock `AutomationProperties.Name` tracks `.Text` exactly; Copy visible label "Copy" with tooltip "Copy router port-forwarding note to clipboard".
- **Copy:** retry-safe clipboard set (4 attempts), audit `port-forward-copied: {note}`, "Copied" 1.5 s flash.
- **Unit pins (+5; suite 991/991; goldens unchanged).**

### Live verification - disposable `553665291b2547dea729db7dd17d05c5`
- **TEST A PASS** - Range: helper text absent from UIA (panel Collapsed). Fixed: panel visible, UIA Name = `Forward TCP 6881 and UDP 6881 on your router`; the F1 engine-restart bar appeared (baseline exists after the BT fixture job spawned the engine).
- **TEST B PASS** - `FixedTcpPortBox=51413`, `FixedUdpPortBox=51414` -> helper text live-updates to `Forward TCP 51413 and UDP 51414 on your router`; TextBlock UIA `Name` tracks `.Text` exactly; Copy click -> Windows clipboard contains exactly that string; audit `port-forward-copied: Forward TCP 51413 and UDP 51414 on your router`.
- **TEST C PASS** - "Restart engine to apply" (F1): audit `oldPid=8040 newPid=5144 resumed=0 reattached=0`; new child spawn args AND RPC `aria2.getGlobalOption` both report `listen-port=51413`, `dht-listen-port=51414`; persisted `PortMode=1/51413/51414`; reopened dialog's helper note reads back the exact 51413/51414 string; individual `Reset Port mode` restores Range + hides the panel (UIA no-match) + re-lights the F1 bar (staged diff); dialog closed with Cancel.
- **TEST D PASS** - harness stopped; `netstat` clean; production `%LOCALAPPDATA%\Gannet` **13/17 byte-identical**; sentinel absent; markers NONE; orphans untouched; installer untouched; 6 evidence PNGs valid magic.

### Honest incidents
- The `select` (Tier5_KeyboardNav) action on the WPF ComboBox flips the page to "File Types & Rules" via the dialog's mnemonic instead of picking the combo item; the combo was driven by click-to-expand + ListItem click (the reliable path). No product defect.
- Fresh disposable profile had no F1 engine baseline at launch; the hybrid v1+v2 fixture job (State=3 Completed) established it (audit `spawn startup`), enabling TEST A's bar verification and TEST C.
- App's "Clipboard link" popup fired at launch from a leftover report clipboard; dismissed with Cancel.
- Engine-restart happened with `resumed=0reattached=0` because the payload row was already State=3 Completed (honest; nothing to resume).

## 2. Release readiness (final)
- Suite **991/991**; build 0/0; production 13/17; sentinels NONE; markers NONE; orphans untouched; installer untouched; evidence PNGs valid.
- v1 NOT GO (gates: AT-01 production install awaits explicit owner authorization; AT-15 v1.1 not started by policy).

## 3. Feature inventory status (Spec-Complete loop)
Done: **F1** (0.42), **F2** (0.43), **F3** (0.44), **F4** (0.45), **F5** (this task). Remaining: **F6** A6 (4 missing Page-4 warning copies), **F7** B5 (allocation by volume + probe), **F8** B4 (adapter VPN guard), **F9** B1 (presets + line speed), **F10** B2 (per-torrent overrides), **F11** B3 (speed schedule), **F12** B6 (Stalled state), **F13** B7 (tracker file import), **F14** B8 (.aria2 cleanup + 3-choice delete), **F15** B9 (diagnostics copy) — v1/v1.1; **F16**..**F21** — v2 (separate engine, inspector, watch folder, seed-existing, redacted export/import, SegmentSizeProbe flake).

## 4. For the reviewer (Gemini)
Claims to re-accept: TEST A (panel absent in Range; exact 6881/6881 default in Fixed; F1 bar), TEST B (live text update + clipboard exact readback + audit line), TEST C (restart + RPC readback + persisted round-trip + Reset/Range + bar re-lit), TEST D (production 13/17, sentinels NONE, markers NONE, orphans, installer untouched, PNGs valid), the defense-in-depth note that the F1 orchestrator's `resumed=0/reattached=0` is honest for an already-Completed row, the `select`-mnemonic incident as a DeskPet tooling quirk (not a product bug), and the full release-gate restatement. No production data touched; no installer executed; all verifications disposable/`--test-mode`/loopback only.
