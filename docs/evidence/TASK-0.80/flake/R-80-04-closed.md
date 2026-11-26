# R-80-04 (CLOSED) — DP-80-13 resource budget measured

DeepSeek required CPU < 2% and RPC < 200 KB/s for the 100-seed-goal soak, or an explicit residual.

Measured (`soak/DP-80-13/resource-budget.json`):
- Sampler: `Process.TotalProcessorTime` + `Stopwatch` around 100 evaluation cycles of 100 torrents.
- Raw tight loop: 1.047 CPU-seconds over 0.901 wall-seconds (116% of one core) — expected for a
  back-to-back benchmark, not the 60-second periodic loop.
- Per 60-second cycle: **0.01047 CPU-seconds → 0.0174% of one core** (budget 2.0%) — PASS.
- RPC bytes from F21's evaluator: **0** by construction — `SeedGoalEvaluator`, `RatioLedger` and
  `SeedGoalStore` are in-process SQLite + POCO with no HTTP client; the live-engine RPC legs are
  separate bounded DPs. Budget 200 KB/s — PASS.

Status: **R-80-04 CLOSED** (measured within budget; sampler and normalization recorded).
