# deepseek.review — DP-80-18 (seed-time timer start)

- claim: `seed-time` counts from payload complete (`onBtDownloadComplete` / `seeder=false→true`),
  not from add. A restart during seeding must use the persisted payload-complete timestamp, not the
  current session's observer start, or the timer silently resets and extends unlimited seeding.
- manual_check: added `SeedGoalRow.PayloadCompleteAt` + `SeedGoalStore.SetPayloadCompleteAt`;
  new pin `SeedGoalStore_PayloadCompleteAtSurvivesRestart` passes (46/46 §5 pins).
- decision: CONFIRMED — correctness gap found by the review and fixed in Core. This is the review
  earning its place: DP-80-18 changed the implementation before the report was finalized.
