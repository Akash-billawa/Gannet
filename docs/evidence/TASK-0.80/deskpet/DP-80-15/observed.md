# DP-80-15 — pre-run design review — observed (2026-11-20)

DeskPet chat with DeepSeek; full exchange in `deepseek/full-chat-transcript.txt`.

Question: which assertion fails if `force-save=true` were not set before seed-stop?
Answer: `.aria2` control-file existence after restart (session entry also missing).
`expected_failure_class = evaluator` (goal-met → force-save → stop sequence).

Manual check: DP-80-04 live run showed force-save true, `.aria2` present, payload preserved.

Verdict: **PASS** — `deepseek/review-DP-80-15.md`.
