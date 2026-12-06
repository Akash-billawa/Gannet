# 20 — Torrent payload integrity: from "Complete at 56.3 KB" to verified payload

**Date:** 2026-11-11 · **Product commit:** `f5c7405` · **Prerequisite commits:** `5944abe` (descriptor saved as `.torrent`), `1559780` (`.aria2` resume recognized)

## 1. The defect (exact reproduction evidence)

Two Kali Linux torrent downloads, three screenshots supplied on 2026-11-10:

| Observation | During transfer | Completion dialog | Download list |
|---|---|---|---|
| Filename | `kali-linux-2026.3-installer-netinst-amd64 (3).iso` | same file | same file |
| Size | 712.0 MB expected, 263.0 MB transferred | **56.3 KB** | **56.3 KB** |
| Speed | 37.4 MB/s | 2.3 KB/s | — |
| Status | progress 36.9% | "Download complete" | "Complete" |

Same shape on older rows: `kali-linux-2026.3-installer-netinst-amd64.iso` showed `aria2c exited with code 13` with `Downloaded: 0 B`, and `kali-linux-2026.3-installer-amd64 (1).iso` / `…amd64.iso` were 385,704 B "ISOs".

## 2. Root cause (proven, not hypothesised)

Filesystem and metadata audit on 2026-11-10/11 (`C:\Users\Akash\Downloads`):

- `kali-linux-2026.3-installer-netinst-amd64.iso` (746,586,112 B) — head bytes `45 52 08 00 …` = real ISO 9660 payload. Downloaded 22:53 from the swarm at 35 MB/s.
- `kali-linux-2026.3-installer-netinst-amd64 (3).iso` (57,634 B) — head bytes `64 38 3a 61 6e 6e 6f 75 6e 63` = ASCII `d8:announce` = **bencode torrent descriptor**, the same bytes as the `.torrent` file.
- `kali-linux-2026.3-installer-amd64.iso` / `(1).iso` (385,704 B each) — bencode descriptor bytes as well.

Mechanism:

1. An earlier descriptor-only download saved the `.torrent` **onto the payload's `.iso` path** (before `5944abe`).
2. aria2 was invoked with `--out=<uniquified name>.iso`. aria2's manual states `--out` **cannot name BitTorrent or Metalink outputs**; the payload is written under the descriptor's *internal* `info.name` instead.
3. The payload (712 MB) therefore landed under the descriptor name, while the row tracked the `--out` target path — the path now occupied by the 57,634 B descriptor bytes.
4. For fresh uniqueness-exempt runs aria2 refused the pre-existing foreign file with exit 13 (`--allow-overwrite=false`); the "complete" row then read whatever sat at its target — 56.3 KB of bencode — and reported it as Complete.

The progress window was honest (it reported aria2's payload statistics); the row/completion path was not (it read the wrong artifact).

## 3. Fix (commit f5c7405)

**aria2 invocation**

- Removed `-o/--out=<name>` (documented unusable for BT).
- Added `--select-file=<index>` and `--index-out=<index>=<fileName>` (PATH is relative to `--dir`). The 1-based index comes from the parsed descriptor (`TorrentFileInfo.Index`, new).
- Added `--check-integrity=true` — aria2 now refuses to finish a damaged payload (exit 32 rather than a false success).

**Completion gate — exit 0 no longer means Complete**

Before marking Complete the engine requires: the selected file exists at the expected path, its byte length equals the descriptor-declared payload length, and the file does not look like a bencode descriptor. Any failure → Error with an actionable message, never Complete.

**Preflight on an occupied target (non-destructive)**

`TorrentPayloadGuard.DecideTarget`:

- `.aria2` control file present → resume with the existing partial (aria2 re-verifies pieces).
- Length matches descriptor + single-file torrent with piece data → verify the file piece-by-piece **locally** (SHA1 per piece); match → Complete instantly (no swarm needed); mismatch → step aside.
- Length matches but no piece data → let aria2's hash check arbitrate (exit 0/32).
- Anything else (foreign bytes, wrong length, unverifiable) → step aside to the next free `name (N).ext` sibling; foreign data is **never** truncated or overwritten.
- Explicit operator overwrite only: `row.ForceOverwrite` → scoped `--allow-overwrite=true` for that run only. Global overwrite was not enabled.

**State plumbing**

`DownloadResolution` → `AddDownloadRequest` → `DownloadRow` → `PersistedDownload` → restore path now carry `TorrentPayloadIndex` (int?, persisted; legacy stores read as 1). Row byte counters initialise from the **declared payload size**, so progress window / completion dialog / download list agree.

**Error reporting**

`MapExitCode` maps aria2 exit codes to actions. Exit 13 reports: conflicting filename, full destination path, existing file size, whether a `.aria2` control file exists, the safe actions (pick another filename / remove or rename the existing file / keep the `.aria2` for resume), plus aria2's own last stderr line. Exit 11/12 (same file / same info hash active), 16/17/18 (create/I/O/dir), 25/26 (bad bencode / corrupt torrent), 32 (checksum) are mapped the same way.

## 4. Test results (Core suite, from the committed tree)

- **523 passed, 0 failed** (498 before; +25).
- New: `TorrentPayloadEndToEndTests` (4 aria2c-driven fixture tests against a synthetic single-file torrent — complete-at-target succeeds via integrity check; **descriptor-bytes-at-target never Complete and bytes unchanged**; missing payload with no swarm does not Complete; truncated payload does not Complete), `TorrentPayloadGuardTests` (decision table + SHA1 verify accept/reject cases), `BitTorrentDownloaderTests` additions (exit 13 message contents, `.aria2` hint, exit 9/11/12/16/25/26/32 mapping, bencode sniffing).
- Resolver/landing/HTTP suites (FF-0013-adjacent, Ubuntu/landing resolution, FF-0002/0005/0006 fixtures) unchanged and passing.

## 5. Live Kali verification (this laptop, 2026-11-11)

Build: installer `dist/SetupGannet.exe` from commit `f5c7405` (+ user's uncommitted in-flight theme work), installed after user approved "Install + verify existing ISO" (user clicked **Install** in the `Gannet setup` window; DeskPet consent ladder declined to bypass).

Flow via Add URL → paste `https://kali.download/base-images/kali-2026.3/kali-linux-2026.3-installer-netinst-amd64.iso.torrent` → **Payload** pill preselected → Start Download.

| Check | Result |
|---|---|
| Metadata resolved in dialog | **PASS** — "Torrent link: kali-linux-2026.3-installer-netinst-amd64.iso · 712.0 MB · 1 file", Payload pill selected, "payload 712.0 MB · aria2c" |
| Fresh row target (uniquified vs claims/disk) | `kali-linux-2026.3-installer-netinst-amd64 (4).iso` |
| Transfer | **37 s**, avg 19.2 MB/s, `--index-out=1=…` path honoured |
| Completion dialog | **PASS** — Size 712.0 MB · path `C:\Users\Akash\Downloads\kali-linux-2026.3-installer-netinst-amd64 (4).iso` |
| Download list | **PASS** — row at top, Complete, **712.0 MB** |
| `downloads.json` row | **PASS** — `State: 3`, `TotalSize: 746586112`, `StreamType: torrent`, `TorrentPayloadIndex: 1`, `ActiveMilliseconds: 37016` |
| `.aria2` control file | created at run start, **removed by aria2 after verification** |
| `.iso.torrent` side artifact | 57,634 B descriptor saved by aria2 next to the payload (`--follow-torrent=true` default) — retained (benign, keeps resume) |
| Independent piece verification | **2848/2848 SHA1 pieces OK** vs the descriptor (piece length 262144) — verified outside Gannet |
| Payload byte-identity | SHA-256 `0DD3E70F2E0B092286B29355450BC79A034A13FB1D5B4BF83C297149115258CD` — **identical** to the previously finished `kali-linux-2026.3-installer-netinst-amd64.iso` |
| Pre-existing `kali-linux-2026.3-installer-netinst-amd64.iso` and `(3).iso` | untouched |

## 6. Fresh disposable sandbox (Windows Sandbox, portable build)

Config `Gannet-Manual-Testing.wsb` (networking disabled, portable read-only). Result in `Results/sandbox-session.log`: fixtures validated, app launched, **"registration status: registered + verified for Edge"**, Tip-of-the-Day visible ⇒ portable package boots in a clean machine. **PASS** for package launch. Kali end-to-end is **NOT RUN** in the sandbox (no network by design); it was verified on the host (§5).

## 7. Package hashes

- Portable: `C:\REA\Gannet-Manual-Testing\Results\Gannet-Portable-payloadgate.zip` — 75,678,128 B — SHA-256 `2B2B3944560DA0FD6A9A64F9713402374D2F9AFF8A0C9962153ACD3F266B4E54` (includes `aria2c.exe`, 5,649,408 B).
- Installer: `C:\REA\Gannet\dist\SetupGannet.exe` — 358,010,359 B — SHA-256 `E49FCB08789F478A4A9CB60C86FA0B384B0015F5AC849C52309AF55A28437C82`.
- App-data backup before install: `C:\REA\Gannet-Manual-Testing\Backups\Gannet-20261111-053010-payloadgate\` (complete copy of `%LocalAppData%\Gannet`).

## 8. Evidence paths

- Completion dialog: `…Temp\deskpet\shot-4915370-1794368932752.png`
- Download list (row Complete 712.0 MB): `…Temp\deskpet\shot-4198336-1794368960140.png`
- File Info dialog (payload choice): `…Temp\deskpet\shot-20319548-1794368826341.png`
- Sandbox session log: `C:\REA\Gannet-Manual-Testing\Results\sandbox-session.log`
- Sandbox app boot: `…Temp\deskpet\shot-6425598-1794369169552.png`
- Failing rows (pre-existing, preserved): `downloads.json` entries showing `aria2c exited with code 13` and the `(3).iso` Complete 57,634-B row — left as-is by design (user data).

## 9. Remaining limitations

1. Multi-file torrents download the selected file only, flattened into the target folder; the descriptor's directory structure is not recreated.
2. Local piece-hash verification covers **single-file** torrents; multi-file relies on aria2 `--check-integrity=true`.
3. Descriptor side files created by Gannet before 4e98e09 (`<name>.iso.torrent`, e.g. in `C:\Users\Akash\Downloads`) remain on disk — they are never overwritten or deleted by Gannet; they are inert now (the fix no longer writes them) but the user may remove them manually.
4. Legacy false-Complete rows (`(3).iso` 56.3 KB shown as Complete) remain in the user's list: the file genuinely is 57,634 B of descriptor on disk, so the UI is now accurate; removal is a user decision.
5. FF-0013 / FF-0002 / FF-0005 / FF-0006 interactive re-test: **NOT RUN** this session (code paths unchanged; suite passes). Portable launch re-verified in sandbox.
6. Windows Sandbox close requires the user's consent click (DeskPet consequential-action gate).

## 10. Addendum — the resume exit-13 (2026-11-11, user-driven re-test)

**Defect the first fix missed.** After `f5c7405` installed, every *re-run* of a torrent row still died with exit 13. Root cause, reproduced from the machine's own state: aria2 saves a remote `.torrent` descriptor into `--dir` by default. The first run of the Kali row created `kali-linux-2026.3-installer-netinst-amd64.iso.torrent` (57,634 B) in the download folder. Every subsequent run then tried to rewrite that descriptor with `--allow-overwrite=false`, failed with **exit 13 before the payload started**, and Gannet mis-attributed the conflict to the payload path (message said "the destination already contains a file ... (the file is missing)" with nothing there).

**Fix (`4e98e09`):** aria2c now invoked with `--follow-torrent=mem`; the descriptor is kept in memory and never written next to the payload. Resume via `.aria2` is unaffected. Args extracted into `BitTorrentDownloader.BuildArguments` with unit-test contract coverage; regression test `PreExistingDescriptorSideFile_ResumeDoesNotDieWithExit13` drives real aria2c against a loopback `.torrent` server with a pre-existing stale side file and asserts it does not die with exit 13.

**User-verified on the laptop (2026-11-11, 13:28):** after installing the `4e98e09` build, the user closed Gannet, installed `SetupGannet.exe` (SHA-256 `DD3333FB...`), relaunched, and resumed the Kali row herself. Outcome:

| Check | Result |
|---|---|
| `.iso.torrent` side file during re-run | **not re-written** (timestamp unchanged 09:17) |
| Payload re-download | **746,586,112 B, 51.1 s**, fresh aria2 run |
| Row state | **`State 3` (Completed)**, `Error: null`, `ActiveMilliseconds: 51095` |
| Byte identity | SHA-256 `0DD3E70F2E0B092286B29355450BC79A034A13FB1D5B4BF83C297149115258CD` |
| List display | **Complete · 712.0 MB · "Completed 1m ago"** |

**Corrections to earlier claims in this document.** (a) The 746,586,112-byte `kali-linux-2026.3-installer-netinst-amd64.iso` from 2026-11-10 22:53 was produced by a *manual aria2 swarm-probe I ran in an earlier session*, not by Gannet and not by IDM (IDM's own databases contain zero Kali references). (b) The 2026-11-11 03:47Z "live Kali verification" demonstrated the happy path only; every resume after it failed with exit 13 and the row error was reported — the completion-dialog evidence from that run was real but its happy path was not representative of the resume flow. (c) The "Download Complete" dialog she interacted with on 2026-11-11 was Gannet's own `DownloadCompleteDialog` (element names match `DownloadCompleteDialog.xaml` exactly) — IDM was installed and untouched by the Kali work.

**Final acceptance for this defect:** Kali metadata resolution PASS (unchanged), payload selection PASS (unchanged), fresh destination download PASS, **resume re-test PASS** (user-driven), descriptor side-file collision eliminated (arg contract, `--follow-torrent=mem`), piece verification PASS (aria2 `--check-integrity=true` + Gannet's own gate; SHA-256 match), torrent-only path unchanged. FF-0013 / FF-0002 / FF-0005 / FF-0006 interactive re-tests remain NOT RUN.

