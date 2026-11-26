# DP-80-16 — post-run log gap + classification — observed (2026-11-20)

DeskPet chat with DeepSeek; full exchange in `deepseek/full-chat-transcript.txt`.

Question: which event is missing if `PositionRestorer` did not fire after seed-resume?
Answer: `position.restored{from_pos,to_pos,cause=seed_resume}`; `seed.resumed` still journals but
with `position_restored=false`, and `tellWaiting` order changes (T3 applies to seeds).
`expected_failure_class = controller` (F21 wiring of F5's restorer).

Manual check: DP-80-06 live run showed position_restored=true and order unchanged.

Verdict: **PASS** — `deepseek/review-DP-80-16.md`.
