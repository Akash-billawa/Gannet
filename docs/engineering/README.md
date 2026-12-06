# Gannet — Engineering Home

Project tracking for the Gannet production-readiness mission (authoritative source:
`docs/Gannet_Torrents_Upgraded_Spec_Complete.pdf`, 27 pages).

Last updated: 2026-11-13 12:45 (OpenCode session) · Tested identity below.

## What this folder is

- The authoritative requirement register, risk register, release gate tracker.
- Product-state snapshot. Not marketing; every status is backed by evidence in
  `docs/evidence/torrent-v1/` or is marked NOT RUN/NOT VERIFIED.

## Documents

| Document | Purpose |
|---|---|
| `ROADMAP.md` | Delivery phases, gates, completion policy |
| `REQUIREMENTS-TRACEABILITY.md` | Requirement and acceptance-test register (current) |
| `ARCHITECTURE-DECISIONS.md` | ADR log |
| `SECURITY-REGISTER.md` | Security findings S-xxx |
| `TEST-RESULTS.md` | Test/evidence log |
| `DEFECT-REGISTER.md` | Defects and residual risks |
| `RELEASE-CHECKLIST.md` | Release-gate checklist |

## Current identity snapshot (verified 2026-11-13, TASK 0.11)

| Item | Value |
|---|---|
| Repository | C:\REA\Gannet | HEAD b1aa8f5 | branch master |
| Uncommitted work | ~90 status entries vs HEAD (torrent v1 + D-002..D-022/D-016..D-022 fixes + TASK 0.2..0.11), **not committed** |
| Release build | 0 errors, 0 warnings (re-verified 2026-11-13, TASK 0.11) |
| Core test suite | 780/780 passing, Release, net8.0 (re-verified 2026-11-13, TASK 0.11; incl. DELETE-01..20, D001-03..05, StartupRegistrationTests, DestinationGuardTests) |
| Live production store | **NOT 13/13 at close of TASK 0.9**: 11/13 byte-identical to pristine backup; `settings.json` + `store-audit.log` show same-content DPAPI re-encryption/audit appends by an **external** Gannet instance at 13:48-13:50 (pids 31104/35672/17440 - not this session's isolated launches; no user settings/download records lost). `com.gannet.host*.json`: restored and hash-verified (TASK 0.8). **HKCU Run\Gannet: restored to the installed production executable (TASK 0.9), other Run entries untouched.** |
| Installed production build | Present: `%LOCALAPPDATA%\Programs\Gannet\app\Gannet.Shell.exe` (byte-identical to `publish_out\Gannet.Shell.exe`, hash E9C78119..., installer layout + Gannet.Host.exe + aria2 1.37.0/ffmpeg/yt-dlp present) |
| Bundled aria2 | 1.37.0 | SHA-256 BE2099C214F63A3CB4954B09A0BECD6E2E34660B886D4C898D260FEBFE9D70C2 (matches publish_out\aria2c.exe) | features reported by aria2.getVersion: Async DNS, BitTorrent, Firefox3 Cookie, GZip, HTTPS, Message Digest, Metalink, XML-RPC, SFTP |
| OS | Windows 10 Pro build 26300 (registry ProductName/CurrentBuild), 1920x1080, 96 DPI |
| DeskPet | 1.2.0 (installed installation; bridge connected; uiCompanionConnected: true, openCodeIntegrated: true, emergencyHalted: false) |
| ChatGPT (Edge) | Existing conversation One Job Session in Microsoft Edge, tab index 14, contains the Gannet mission |

## Status legend

- NOT STARTED — nothing implemented
- IN PROGRESS — implementation underway, not fully verified
- IMPLEMENTED — code exists, no acceptance evidence
- TESTED — verified by tests/evidence at the level recorded
- VERIFIED — meets spec + acceptance evidence at the level claimed
- BLOCKED — cannot proceed; reason recorded
- NOT RUN — not executed this cycle

"TESTED" or "VERIFIED" always names the evidence level (unit / mock-RPC / real bundled binary / actual local swarm fixture / application runtime / full restart / packaged). Unit evidence never implies acceptance pass.

## Hard testing rule (TASK 0.7 - D-017)

**NO APPLICATION-LEVEL TEST MAY RUN WITHOUT A VERIFIED ISOLATED PROFILE.**
Test runs use --test-mode --test-profile <profile> with a sentinel created by
IsolationGuard.CreateIsolatedProfile. The production profile is never touched by tests.
Effective download destinations are additionally gated by DestinationGuard (TASK 0.7):
they must remain canonical descendants of the sentinel-authorized Downloads root.
Browser-native-messaging registration is test-mode aware (TASK 0.8): an isolated run
never writes production manifests or the HKCU Run key (both skip with sanitized
diagnostics in its own logs). Windows autostart (HKCU Run key) is preference-gated and
test-mode aware (TASK 0.9): an unrelated settings save performs zero registry writes;
a test-mode launch never writes/removes the Run key; explicit enable registers only
the verified installed production executable (dev builds refused). See TEST-ISOLATION.md.

Remaining gaps (OPEN): R-01 — the external Gannet instances (PIDs 31104/35672/17440)
that rewrote settings.json/store-audit.log at 13:48–13:50 remain unattributed (no
4688 auditing / Sysmon / Prefetch; no user data lost). See HANDOFF-task-0.9.md.
