# Errata — redaction scan metadata (TASK 0.94–0.97)

Filed by the implementer, 2026-11-23. **This is a factual metadata correction only — no reviewer verdict was changed.** Every task remains at its filed status (COMPLETE, Qwen reviewer classification, owner acceptance pending).

## Root cause

A redaction scanner script (`redact93.ps1`) hard-coded `docs\evidence\TASK-0.93` as its scan root. It was mistakenly reused while assembling the evidence bundles for TASK 0.94–0.97, so those bundles quoted TASK-0.93's scan coverage (**40 files / 4,525,691 B**) instead of their own. The same wrong number was supplied to Qwen when posting the §10 reports, and Qwen repeated it in the filed classification files.

## What was wrong, and what was not

- **Wrong:** the *coverage metadata* (number of files scanned, bytes scanned).
- **Not wrong:** the substantive security result. The strict redaction scan reported **0 credential hits** in every task, and that verdict is unaffected — the wrong scanner was also clean, and the correct per-task re-scan below is also clean.

## Authoritative re-scan (2026-11-23)

Re-run with `redact-tasks.ps1` using the same exclusions and the same six pattern families (passkey; rpc-secret/api-key/auth/password/secret; magnet btih ≥32; token/passwd/pwd; credential-in-URL; Bearer). The scanner methodology was validated by exact match against TASK-0.98's independently-produced bundle (42 files / 4,448,288 B).

| Task | As-filed (wrong) | Correct | Credential hits |
|---|---|---|---|
| TASK-0.94 | 40 files / 4,525,691 B | **36 files / 4,909,768 B** | 0 (unchanged) |
| TASK-0.95 | 40 files / 4,525,691 B | **36 files / 4,827,637 B** | 0 (unchanged) |
| TASK-0.96 | 40 files / 4,525,691 B | **40 files / 4,904,260 B** | 0 (unchanged) |
| TASK-0.97 | 40 files / 4,525,691 B | **47 files / 4,347,228 B** | 0 (unchanged) |
| TASK-0.98 | 42 files / 4,448,288 B | 42 files / 4,448,288 B (correct at filing) | 0 (unchanged) |

Counts are a snapshot taken after all parallel evidence agents had landed; the strict result (0 hits) held at every scan.

## Files corrected

For each of 0.94–0.97: `build/redaction.md`, `build/redaction-scan.txt`, `build/g1-g15-attestation.md`, and `qwen/final-classification.txt`; plus `TASK-0.97/RESULTS.md`. Each Qwen classification file also carries a short `[IMPLEMENTER ERRATA 2026-11-23]` line recording that only scan metadata was corrected and no verdict was altered.

## Standing rules

No Git operations · classification files retain their COMPLETE verdict and owner-acceptance-pending status · no self-acceptance · production profile untouched.
