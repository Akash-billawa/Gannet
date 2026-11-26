# DP-82-24 — observed

Tier + reason + verdict: **REAL-ENGINE** | CPU/RPC/apply budgets require a live engine and cannot be
observed through a UI affordance; evidence is the S2 conforming soak against the real bundled aria2c
with a real loopback transfer. Verdict **PASS** (all budgets; see note on journal-budget basis).

Artifacts (PRE-FIX profile — see R-82-04):
- `docs/evidence/TASK-0.82/integration/S2-conforming.json` — raw harness output for conforming run
  `s2conform-fe79adc5` (6.019971 h). **LABEL: PRE-FIX 60s-tick profile** — valid only for the
  pre-fix build; its CPU/journal/WS/idle-RPC numbers do NOT cover the shipped 1s-driver build.
  NOTE: its `journal_bytes` field is an uncheckpointed read and its `verdict: PASS` was computed
  from that wrong number; it is retained unchanged as raw evidence.
- `docs/evidence/TASK-0.82/integration/S2-conforming-journal-audit.md` — honest correction: true
  checkpointed DB start 28,672 B / end 81,920 B (delta 53,248 B), 126 events; per reviewer
  adjudication AD-82-01 the budget passes on both the raw delta rate (207.3 KiB/day) and the
  20-window projection (74.3 KiB/day), threshold unchanged at 256 KiB/day.
- `docs/evidence/TASK-0.82/integration/S3-debounce-and-offset-trace.json` — S3 apply/debounce evidence.
- `docs/evidence/TASK-0.82/integration/S1-DST-oracle-traces.json` — S1 oracle evidence.

Measured (S2 conforming, 2026-11-21): 6.019971 h ≥ 6 h; 361 ticks at 60 s; 14 short windows →
14 expected boundaries → 14 applies; engine read-back 2,000,000 matched at every boundary;
0 changeGlobalOption calls on all 361 idle evaluations; CPU 0.0216% ≤ 0.10%; working set
13,836,288 → 13,262,848 B (decreased); real bundled aria2c + real loopback transfer; 0 engine
deaths/restarts.

**Relabel (Q-82-08):** `integration/S2-real-engine.json` (~0.13 s, compressed clock) is a
**functional real-engine boundary test** — 14 crossings → 14 applies → read-back matched — and is
NOT a soak. It must not be cited as §9 S2 conformance anywhere. The conforming soak is the
≥6 h artifact above.

Timestamp: 2026-11-21 (re-observed against conforming artifact `s2conform-fe79adc5`;
disposable `--test-mode --test-profile` only; production profile untouched).
