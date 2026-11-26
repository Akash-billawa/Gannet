# DP-78-02 — LIVE global apply with read-back — observed

Proven on a real aria2c 1.37.0 engine (loopback, disposable) via `integration/real-engine.json`
and `build/capability.json`.

- `aria2.changeGlobalOption` accepted `max-overall-upload-limit=2M`; `getGlobalOption` read back
  `2097152` → `status=applied`.
- `bt-request-peer-speed-limit=50K` read back `51200` → `applied_normalized` (0.74 discovery),
  NOT `drift_detected`. Store adopts the canonical value.
- Unit pins: `GlobalApplier_AppliesLiveOptionAndReadsBack`, `GlobalApplier_NormalizationClassifiedAsAppliedNormalized`,
  `GlobalApplier_ReadBackMismatchReverts`.

DeskPet UI leg (change value in Settings grid, observe receipt) remains for the full DP matrix.
