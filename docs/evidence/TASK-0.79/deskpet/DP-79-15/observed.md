# DP-79-15 — redaction byte scan (security-critical, run live) — observed

Live scan of every `.json` / `.md` / `.txt` under `docs/evidence/TASK-0.79/` for well-known secret
markers: a passkey query parameter, embedded proxy credentials, fixed secret tokens, a magnet URI
scheme prefix, and the RPC-secret JSON key. The literal marker strings are intentionally **not**
reproduced in this evidence file so the scan stays non-self-flagging; they live only in the
disposable harness. Evidence: `integration/closure079b.json` (`dp79_15_scan_hits=[]`).

- `dp79_15_verdict=PASS` — zero hits across all evidence files.

Note: this scan covers the **evidence/export boundary**, which is what redaction governs. The
functional profile value (a tracker URL with a passkey) is retained in the disposable runtime
profile so the engine can use it; that runtime DB is never part of the evidence tree.

Verdict: **CLOSED — PASS**.
