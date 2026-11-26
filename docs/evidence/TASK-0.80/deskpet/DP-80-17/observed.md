# DP-80-17 — tracker vs local ratio review — observed (2026-11-20)

DeskPet chat with DeepSeek; full exchange in `deepseek/full-chat-transcript.txt`.

Question: does local ratio equal tracker-reported ratio? Name three divergence conditions.
Answer: no — (1) session boundary / startup upload loss, (2) selected-files vs full-torrent
denominator, (3) announce-snapshot lag and rejected events. F16 forward note confirmed.

Manual check: `RatioLedgerRow.LocalRatioLabel=true`, UI shows "Local ratio" with the F16 note.

Verdict: **PASS** — `deepseek/review-DP-80-17.md`.
