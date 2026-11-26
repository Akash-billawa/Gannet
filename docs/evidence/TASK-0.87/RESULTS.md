# TASK 0.87 — F6 Bitfield Tiers & Streaming Piece Prioritization — evidence & report

## Status line
**COMPLETE (Qwen reviewer classification, spec v1.1)** — owner acceptance pending. §0 ACCEPTED (3 CRs APPROVED → AD-87-01/02/03). 56/56 pins; 20/20 DPs (6 UI / 6 REAL-ENGINE / 8 API), DP-07 shipped-root PASS; Core 2256 = 2200 + 56, Installer 4/4, Release 0/0; stress S1/S2 PASS; redaction 0 hits. §7 2/2 CONFIRMED; arithmetic correction accepted. The agent does not self-accept.

## Freeze
- Spec v1.0: SHA `D713473EB5758800D63FD18BF0A2D62B101E142BBD80A7482613332932EF2C26`, 24,794 B / 24,559 chars.
- Spec **v1.1 (authoritative)**: SHA `573E945D4BC6915CB25BEE59933CDEEECA00453B8FC49E9B22545E2055FC8B23`, 27,550 B / 27,292 chars. Amendments AD-87-01/02/03 (all APPROVED Option 1).
- `spec-freeze.txt`; §0.4 encoding scan `build/encoding-scan.txt` (CLEAN — only the pattern-definition line hits).

## §0 binding pass
B1–B20 anchored in `binding-table.md`; full 64-hex SHA256 for 1,541 anchored files in `build/binding-hashes.txt`.
- **B2 capability verdict (live probe, bundled aria2 1.37.0):** `bt-prioritize-piece` is **RESTART_SCOPE** (`RESTART_RESUME`, `OptionClassification.cs:140-144`; absent from six live options at `:23-27`), format `head[=SIZE],tail[=SIZE]`, SIZE default 1M, **NO strict sequential** (`stream-piece-selector=inorder` is `#http, #ftp` only). Confirms AD-87-01.
- **B10 composition root:** `SettingsService.cs` ctor — `Piece = new PiecePriorityHost(ProfileRoot.Root, _journal)` + `DownloadManager.PiecePriorityHook`. Runtime proof = DP-07 (load-bearing).
- **Conflict rule honored:** three CRs raised before any feature code, all adjudicated before implementation.

## §5 pins
56/56 PASS (42 unit + 14 integration; integration set exactly {10,12,13,14,19,24,25,26,27,29,32,36,37,38}). Manifest: `build/pin-manifest.md`. GOV-85-03 self-audit: author and implementer both count 56; retained-unmapped = none.

## TRX arithmetic
- Core: **2256/2256** = 2200 frozen baseline + 56 Task087. Failed/error = 0.
- Installer: **4/4**. Release: **0/0**.
- TRX name-set diff 0.86 → 0.87: **+56 Task087 names, 0 removed**. The 5 pre-existing non-Task086 tests from 0.86 are already in the baseline; none were added or removed in 0.87. Zero baseline loss.
- Artifacts: `build/TASK-087-core.trx`, `build/TASK-087-installer.trx`.

## §9 bounded stress
- `integration/Q87-stress-S1.json`: 200 rapid mode toggles (1/s) ⇒ 1 apply, 199 Gate-blocked, cooldown respected, final mode persisted, PASS.
- `integration/Q87-stress-S2.json`: 200 engage/disengage cycles ⇒ 200 + 200 journal events, 0 engine applies, never auto-inferred, PASS.

## Guards / redaction / ledger
`build/guards.md`, `build/redaction.md` + `build/redaction-scan.txt`, `build/ledger.md`, `build/g1-g15-attestation.md`.

## Soak
RES-87-01 DEFERRED-BY-OWNER per AD-82-02 (recorded, not waived); applies to §9 soaks only.

## §6 DP package
20/20 PASS (6 UI / 6 REAL-ENGINE / 8 API). DP-07 wired-production PASS (shipped root, real engine `getOption` read-back `head=167772,tail=167772`, Gate `allowed`, payload preserved). DP-08..12 shipped real-engine PASS. Test-mode-only CLI trigger disclosed in `build/dp-matrix.md`; normal launches inert (explicit `&& ProfileRoot.TestModeEnabled` guard). Raw witnesses in `deskpet/raw/scenario-*.json`.

## §7 exchanges
Both filed to Qwen — Exchange 1 (preview never auto-engaged; unengaged stays RarestFirst) and Exchange 2 (shipped composition root, Gate cool-down, 0 background bitfield RPC) — in conversation `e650472e-41cc-4002-9e65-48c610201f6c`. Decision pending at time of filing; transcript/classification to be recorded in `qwen/`.

## Status / next
Report posted to reviewer; COMPLETE classification requested. Owner acceptance pending throughout.
