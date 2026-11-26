# schedule.review-01 — pre-run, semantics (Qwen, DEFERRED)

- claim: DST fall-back produces exactly one emission because membership is an instant predicate and emission is value-deduplicated; and precedence is ordered fall-through, not most-restrictive.
- expected_failure_class: `dst_fallback_double_emit` (secondary `precedence_fallthrough_vs_min`)
- manual_check (as posted): R-82-25, R-82-17, R-82-18, S1 (1680 steps / 35 simulated days, emissions == distinct contribution changes, 0 spurious, 0 double-emits).
- decision (round 1): **DEFERRED — evidence insufficient** (claim not falsified); (round 2, after F1–F3) **CONFIRMED** — `qwen/classification-v1.txt`: expected_failure_class `dst_fallback_double_emit` (secondary `precedence_fallthrough_vs_min`) not observed.
- Findings: F1 DST coverage not demonstrated (≥2 transitions both directions); F2 oracle independence (avoid circular count); F3 discriminating precedence case (higher precedence larger value).
- Transcript: `qwen/exchanges-response.txt`. Resolution: F1–F3 addressed in `integration/S1-DST-oracle-traces.json` (both DST directions, independent oracle 168==168 / 28==28, discriminating p0=5M>p1=1M→5M) and CONFIRMED by Qwen round 1.
