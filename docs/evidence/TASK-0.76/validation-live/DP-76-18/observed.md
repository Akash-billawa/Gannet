# DP-76-18 — Locked respects Doctor suggestion — observed (OPEN-MCP-BOUND)

DP-76-18 requires the Doctor card to show a "Locked — unlock first" chip when the suggested
action targets a per-torrent Locked override. Investigation:

- `DoctorContext` / `DoctorEvaluator` / `DiagnosisRanker` (Core) produce diagnoses with a
  `suggestedAction` string but have **no Locked-awareness** — Locked state lives in
  `OverrideStore.IsLocked` / `LockedOptionGuard`, which the Core evaluator does not consult.
- The "Locked — unlock first" chip is a **Shell/UI concern** (`DoctorCardWindow` /
  `DoctorCardViewModel`), and none of the Core Doctor API surfaces it. There is no evaluator-output
  or override-store seam that can prove the chip at API level.

Therefore DP-76-18 cannot be closed via the API-level `CLOSED-API` path used for DP-76-08/11/12/13/16/17.
It needs the DeskPet UI leg (open Doctor on a torrent with a Locked option, observe the chip), which
is blocked: **DeskPet MCP unstable + owner active on shared desktop**.

Status: **OPEN-MCP-BOUND** with this specific per-DP reason (not a group reason, not a code defect).
Carries to V-79 with the remaining UI legs under R-78-01.
