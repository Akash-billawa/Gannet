# DP-80-18 — time goal semantics review — observed (2026-11-20)

DeskPet chat with DeepSeek; full exchange in `deepseek/full-chat-transcript.txt`.

Question: does `seed-time` count from payload complete or from add, and which event starts it?
Answer: payload complete — `onBtDownloadComplete` / `seeder=false→true`, not add and not
`onDownloadComplete`. A restart during seeding must use a persisted payload-complete timestamp.

Manual check: this review found a real gap; added `SeedGoalRow.PayloadCompleteAt` +
`SeedGoalStore.SetPayloadCompleteAt` and pin `SeedGoalStore_PayloadCompleteAtSurvivesRestart` (all
46 §5 pins green).

Verdict: **PASS — review changed the implementation** — `deepseek/review-DP-80-18.md`.
