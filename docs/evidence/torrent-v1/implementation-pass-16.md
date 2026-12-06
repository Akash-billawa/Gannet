# Torrent v1 - Implementation Pass 16: Dedicated Verification Campaign (AT-01..AT-15 Matrix)

Date: 2026-11-15
Status: **VERIFICATION PASS - v1 NOT RELEASE READY**
Author: OpenCode (verification executor); authored 2026-11-15 during the final
release-verification cycle, per the D-004 directive ("create in the dedicated-
testing cycle; do not backdate"). Nothing in this document is backdated: every
referenced artefact was produced on or before 2026-11-15 by the tasks named below.

## Scope of this pass

Pass 16 does not add features. It is the dedicated end-to-end verification and
hardening campaign for the v1 Torrents build, executed 2026-11-13 through
2026-11-15 (TASK 0.13 through TASK 0.39) as the release gate for the v1 target
profile. It exists because D-004 observed that the pre-existing pass documents
(pass-10 through pass-15) were dated 2026-11-12 and covered only engine/unit-level
work. This document consolidates what the dedicated cycle established, what
remains open, and the current contract of the app as shipped.

## What this pass actually covers (work executed, not features built)

1. **Unified AT-01..AT-15 matrix execution and re-verification** across disposable
   isolated profiles only (sentinel `test-run.json`, `--test-mode --test-profile`).
   TASK 0.13 acceptance campaign (2026-11-13) established the baseline
   (PASS 5 / PARTIAL 8 / NOT TESTED 1, defects D-023..D-031 filed). Every
   subsequent task closed one or more of those PARTIAL/FAIL items with live,
   disposable-profile evidence:
   - TASK 0.14 / D-027: tracker passkey persistence eliminated (DPAPI
     protect-at-rest; passkey-requiring loopback tracker proof incl. restart).
   - TASK 0.15 / D-028: fail-closed test-mode refusal; no production writes.
   - TASK 0.16 / D-029: descriptors + session artifacts protected at rest
     (`gannet-descriptor-v1:` whole-file DPAPI, incl. D-031-related resume legs).
   - TASK 0.17 / D-030: no credential material in the live aria2 session file.
   - TASK 0.27: D-023 does not reproduce (retry returns to waiting state; dead-
     tracker magnet behaviour verified).
   - TASK 0.32: per-setting/section Reset implemented + live-verified; D-035 fixed
   (AT-01 golden maps unchanged byte-identically).
   - TASK 0.33: AT-06 Add trackers; TASK 0.34: D-010 tier ordering, AT-10
   PASS/VERIFIED, AT-06 re-consolidation.
   - TASK 0.35: AT-12 (all 5 seeding modes), D-031..D-039 (payload verification,
     IsCancel crash class, silent-seed-degradation, zero-piece wedge).
   - TASK 0.36 / D-025: filesystem pre-flight + residual D-031 rows; TASK 0.37:
     AT-13 (file-collision & delete semantics) + AT-14 (hostile metainfo, RPC
     hardening, DPAPI passkey protection & swarm descriptor redaction) formally
     live-verified and closed; `ConfirmDeleteDialog` accessibility contract;
     `TorrentDescriptorHygieneTests` BEP 12 infohash invariance pin.
   - TASK 0.38: AT-11 PASS/VERIFIED (live apply-scope seam:
     `aria2.changeGlobalOption` / per-GID `aria2.changeOption` on Settings Save;
     D-044 closed; honest UI scope contract). AT-15 audits complete (v1.1 feature
     legs NOT RUN — v1.1 not started, by policy). AT-01 staged-layout verified.
   - TASK 0.39: D-045 duplicate completion-dialog hardening (this document's
     companion task) + D-004 closure (this document) + AT-01 sandboxed
     InstallerOps verification.
2. **Global evidence integrity audit** (TASK 0.38 TEST C): all evidence PNGs across
   task-0.23*/..task-0.37*/ scanned programmatically - 65/65 carry the PNG magic
   bytes and size > 0. DEFECT-REGISTER closed/verified rows cross-checked:
   34 with task/HANDOFF/evidence linkage; 6 legacy 2026-11-13 closures cross-indexed.
   Zero unverified closed P0/P1/P2 defects.
3. **Production integrity audits** (per-task spot checks across the whole cycle):
   13/17 tracked files byte-identical vs `task023-prod-baseline.json`; the 4
   user-launch files unchanged since 2026-11-14 21:49-22:10; sentinels absent;
   fixtures/passkeys absent from production; orphan aria2 processes untouched;
   `dist\SetupGannet.exe` never rebuilt or invoked; no Git operations performed.

## Verified live capabilities (each with disposable-profile evidence)

- AT-01 golden option maps (byte-identical, unit) + Reset round-trips (live) +
  staged self-contained publish boot incl. legacy pre-torrent-seed migration
  round-trip (staged layout only; production install NOT EXECUTED).
- AT-02, AT-03, AT-05, AT-08, AT-09 (campaign, TASK 0.13).
- AT-06 (Add trackers, 0.33; accept via reviewer verdict - see register).
- AT-07 (filesystem/FAT32/long-name preflight, 0.36; D-025 closed).
- AT-10 (tracker tiers deterministic, 0.34; malformed-tracker rejection live).
- AT-11 (apply scopes match labels; live RPC readbacks 0.38).
- AT-12 (all five seeding modes; D-031 residual legs; 0.36).
- AT-13 (collision/cancel/remove/delete byte-identity; 0.37).
- AT-14 (over-limit/traversal/reserved/zero-piece refusals; loopback RPC hardening;
  DPAPI across restart; 0.37).
- Keep suggestion: see `docs/engineering/RELEASE-CHECKLIST.md` for the authoritative
  gate states; `docs/engineering/evidence/task-0.XX-2026-11-15*/` for per-task
  artefacts.

## Explicit limits (not verified / not executed)

- **AT-15**: v1.1 power features do NOT exist in this build; AT-15 legs stay NOT RUN
  until v1.1 is built. The 0.38 audit validated the surrounding gates only.
- **AT-01 production install**: `dist\SetupGannet.exe` is STALE (pre-torrent) and was
  never run. The production install writes `%LOCALAPPDATA%\Programs\Gannet` and the
  NM host manifest under `%LOCALAPPDATA%\Gannet` and kills Gannet processes; it
  requires explicit user authorization and a built installer. Only read-only
  staging/boot verifications were performed (0.38) plus the sandboxed InstallerOps
  verification in 0.39 (INSTALLROOT is redirected to a disposable directory;
  no registry, no shortcuts, no process kills).
- **Public-network trackers**: never contacted; all fixtures loopback-only.
- **`implementation-pass-16.md` (this file)**: this pass is not a new build. It is the
  verification-cycle consolidation. Test totals: suite **930/930** at pass-16 start,
  growing to **931+** with 0.39's added facts; build stays 0 warnings / 0 errors.

## Register state at close of this pass

- D-004: closed by this document (TASK 0.39, 2026-11-15).
- D-045: closed with live + unit verification (TASK 0.39, 2026-11-15).
- All P0/P1/P2 defects: VERIFIED or CLOSED (zero open P0/P1/P2 by end of 0.39).
- Release: **NOT GO** (AT-15 v1.1 not started; AT-01 production install pending
  user authorization).

## Honest criteria (current)

| Requirement | Status |
|---|---|
| AT-01 golden maps + Reset + migration round-trip | PASS (staged boot only; production install NOT EXECUTED) |
| All AT live-verification legs refreshed | PASS (2026-11-13..15, per-task evidence) |
| D-045 idempotency (single completion dialog incl. restart/deletion) | PASS (0.39: hardened guard + outbox latch pin + live A2-style run) |
| Register zero open P0/P1/P2 | PASS (end of 0.39) |
| Evidence integrity sweep | PASS (65/65 PNGs valid) |
| Release verdict | NOT GO |
