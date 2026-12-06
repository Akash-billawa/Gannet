# TASK 0.46 (Feature F5/A5, spec pages 2, 4, 7, 8, 17) - evidence (2026-11-15)

Release stays **NOT GO**. All verification ran inside a disposable `--test-mode --test-profile` profile (`C:\Users\Akash\AppData\Local\Temp\Gannet-TestRuns\553665291b2547dea729db7dd17d05c5`, `gannet-task-0.46-f5-run1-2026-11-15`) against loopback fixture infrastructure only (fixture HTTP 127.0.0.1:41802, tracker 18999, v1/hybrid seeders 6977/6980). No production profile launched or written. Protected orphans 21064 / 28728 / 23384 never touched (re-verified alive). No Git operations. `dist\SetupGannet.exe` untouched (358,108,663 B, mtime 2026-11-12). Suite **991/991** (+5 task pins); build **0 warnings / 0 errors** incl. Installer.

## What shipped (Phases 1-4)
- **Core `TorrentPortForwardingHelper.cs` (new):**
  - `MinPort = 1024`, `MaxPort = 65535`, `ClampPort(int)` (aria2's TCP/UDP range).
  - `FormatFixedPortForwardingNote(int tcpPort, int udpPort)` -> the exact spec string `"Forward TCP {t} and UDP {u} on your router"`; inputs clamped defensively.
  - `TryFormatFixedPortForwardingNote(string? tcpText, string? udpText, int fallbackTcp, int fallbackUdp)` -> parses raw UI text; a missing/unparsable side falls back to the supplied (clamped) last valid value; never throws; the note is always well-formed mid-edit.
  - `IsFixedPortMode(TorrentPortMode)`.
- **Shell UI (`SettingsDialog.xaml`, inserted in the Fixed-ports area, after the Port mode block):**
  - `TorrentFixedPortForwardPanel` (Border, `AutomationProperties.AutomationId="TorrentFixedPortForwardPanel"`, `Background="#0D1A2E"`, Accent border, starts `Visibility="Collapsed"`).
  - `TorrentFixedPortForwardText` (TextBlock; `AutomationProperties.AutomationId="TorrentFixedPortForwardText"`; `AutomationProperties.Name` is set programmatically to EXACTLY the current `.Text` on every refresh; `DialogHelperTextStyle`; wraps).
  - `TorrentFixedPortForwardCopyButton` (Button; visible label "Copy"; `ToolTip="Copy router port-forwarding note to clipboard"`; `AutomationProperties.AutomationId="TorrentFixedPortForwardCopyButton"`; `AutomationProperties.Name="Copy port forwarding note"`).
- **Code-behind (`SettingsDialog.xaml.cs`):**
  - `_lastValidTcpPort` / `_lastValidUdpPort` (seeded 6881), `ParsePortFallback(string?, int)`.
  - `RefreshFixedPortForwardHelper()` - panel visible iff `PortModeCombo.SelectedIndex == 1` (Fixed); both ports parsed (falling back to last valid clamped), text set, and `AutomationProperties.SetName(Text, note)`. Wired to end of `LoadTorrentWorking()`, to `PortModeCombo.SelectionChanged`, and to `FixedTcpPortBox`/`FixedUdpPortBox` `TextChanged`.
  - `OnCopyPortForwardNote` - retry-safe clipboard set (`Clipboard.SetDataObject(text, true)` w/ `Clipboard.SetText` fallback; 4 attempts x 60 ms), audit line `port-forward-copied: {note}`, button flashes to "Copied" for 1.5 s (DispatcherTimer).
- **Unit pins (+5, suite 991/991):** `TorrentPortForwardingHelperTests` - default 6881/6881 exact string; distinct 51413/51414 exact string; clamp (0,1,1023,65536,99999, negatives, int extremes, and clamp through the formatter); raw-text parse (valid, garbage, empty/whitespace, null, out-of-range text falls back, mixed/garbage sides independent); mode visibility rule (Fixed true, Range false).

## Phase 3/2 - live verification (disposable `553665291b2547dea729db7dd17d05c5`)
Fixture infra relaunched + verified before the run (HTTP 41802, tracker 18999, v1 seeder 6977, hybrid seeder 6980). The BT payload job (`gannet-hybrid-v1v2.torrent`, gid later completed State=3 Completed) was used to establish the F1 engine baseline - the F1 bar and every follow-up verification assume a running-or-recorded engine (spec's TEST A premise).

**TEST A - Range vs Fixed visibility & default copy (6881) - PASS.**
- Range mode (persisted default): `aid:TorrentFixedPortForwardText` finds NO UIA match (panel `Collapsed`); screenshot capture `gannet-0.46-testA-fixed-panel.png` of the Fixed-mode row shows Range had no panel (helper collapsed).
- Fixed mode: panel visible with the exact default note `"Forward TCP 6881 and UDP 6881 on your router"` and the `Copy` button (UIA readback `el_TorrentFixedPortForwardText_921d85 name="Forward TCP 6881 and UDP 6881 on your router"`); the F1 "Restart engine to apply" bar appeared immediately on the flip (engine baseline exists; screenshot `gannet-0.46-testA-restart-bar3.png` with the exact amber spec copy). Evidence `gannet-0.46-testA-restart-bar.png` (panel row under the F1 bar).
- NOTE on Default: the Fixed ports and helper default are persisted 6881/6881 (spec). No spec-mandated "6881 default copy" CTA beyond the panel itself exists; the exact default string is unit-pinned and live-verified in the fresh-profile readback.

**TEST B - Live port editing & clipboard copy - PASS.**
- Set `FixedTcpPortBox=51413`, `FixedUdpPortBox=51414`: the helper text live-updates to `"Forward TCP 51413 and UDP 51414 on your router"`; the TextBlock's UIA `Name` tracks `.Text` exactly (live find readback).
- `Copy` click (UIA invoke): Windows clipboard contains EXACTLY `Forward TCP 51413 and UDP 51414 on your router` (`Get-Clipboard -Raw` readback) and audit line `port-forward-copied: Forward TCP 51413 and UDP 51414 on your router` (store-audit.log). Button flashes "Copied" 1.5 s. Evidence `gannet-0.46-testB-custom-ports.png` (TCP/UDP boxes + panel + Copy).

**TEST C - Save + engine restart round-trip & reset check - PASS.**
- Clicked "Restart engine to apply" (F1; the restart flow persists staged settings first). Audit: `engine-restart: recording startup settings disk-cache=16M` -> `spawn startup ...` -> `live-apply: globals applied ... 0/0` -> `engine-restart: oldPid=8040 newPid=5144 resumed=0 reattached=0 reason=user-confirmed restart from Settings Torrents page` (the BT row was already State=3 Completed; nothing to resume - honest).
- Spawn args contain `--listen-port=51413` and `--dht-listen-port=51414`; RPC `aria2.getGlobalOption` returns `listen-port=51413` and `dht-listen-port=51414`. Persisted `PortMode=1 (Fixed)`, `FixedTcpPort=51413`, `FixedUdpPort=51414` (round-trip), and the reopened dialog's helper note reads back `Forward TCP 51413 and UDP 51414 on your router`.
- Individual `Reset Port mode`: working copy restored to Range (helper panel UIA-find returns no match) and the F1 bar re-lights (staged diff Range vs the running Fixed engine) - both verified live. Dialog was closed with **Cancel** (persisted remains Fixed/51413/51414, matching the restarted engine).

**TEST D - Test-harness cleanup & production integrity - PASS.**
- Disposable app closed; fixture HTTP/tracker/seeders stopped; `netstat` clean (two TIME_WAIT remnants); protected orphans 21064/28728/23384 ALIVE and untouched.
- Production `%LOCALAPPDATA%\Gannet`: **13/17 byte-identical** vs `task023-prod-baseline.json` (4 changed = the same user-launch files, unchanged since 2026-11-14); `test-run.json` sentinel absent; marker scan (`SECRET_TOKEN_037`, fixture names, profile hash, `51413`, `port-forward-copied`) **NONE**; `dist\SetupGannet.exe` untouched; all 6 evidence PNGs carry valid `89 50 4E 47` magic; suite 991/991; build 0/0; no Git operations.

## Environment incidents (honest)
- The DeskPet `select` action on the WPF ComboBox (strategy Tier5_KeyboardNav) instead triggers the dialog's mnemonic and flips the page to "File Types & Rules"; the combo was instead driven via `bring_into_view` + click-to-expand + ListItem click (this is the reliable path). No product defect.
- A stale persisted clipboard caused the app's "Clipboard link" monitor popup to fire at launch (it caught a report-body clipboard); dismissed via `aid:CancelButton`. No product defect.
- The F1 restart bar only renders when an engine baseline exists; the fresh disposable profile had no baseline until the BT fixture job spawned the engine. The spec's TEST A bar expectation was verified once the engine was alive (11:30:56).

## AT-11 status after TASK 0.46
Storage/Engine-restart/New-torrents scopes unchanged (0.44/0.42/0.43 all PASS/VERIFIED). F5 touches no AT-11 scope (ports are engine-restart scope; the F1 flow itself was used read-only for verification).

## Release impact
NOT GO (gates unchanged: AT-01 production install awaits owner authorization; AT-15 v1.1 not started).
