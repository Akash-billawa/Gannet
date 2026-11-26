# TASK 0.80 — evidence tier per DP (DeepSeek §2.2)

The spec required DeskPet for every manual test. DeskPet drove the F16 panel live; the Core
harness supplied enumerated assertions that the UI cannot expose. Tier is stated per DP; no DP is
claimed as "18/18 UI".

| DP | Tier | DeskPet leg / specific reason for API tier |
|---|---|---|
| 05 | UI + API | DeskPet set a goal through the F16 editor (`DP-80-05/goal-set-ui.png`); time-goal transition asserted via Core evaluator (`integration/dp80pending.json`) because the test-mode UI has no seeded torrent. |
| 07 | API (specific reason) | AskFirst is a Gate-level decision; F16's Force Stop button exists (visible in `DP-80-08/unverified-warning.png`) but the test-mode engine is not wired, so a UI click cannot produce the Gate decision. Asserted on `gate.decision reason=ask-first-required` + zero remove calls. |
| 08 | UI + API | DeskPet toggled the new `bt-seed-unverified` checkbox (`DP-80-08/unverified-warning.png`); authoritative assertion is `seed.unverified_warning` in the journal (UI warning text did not refresh under programmatic UIA toggle — recorded honestly). |
| 09 | API (specific reason) | Queue-order regression is F5's T3 seam; F16 has no queue-order control (separate F13 queue panel). Asserted on real-engine `tellWaiting` order + `position.restored`. |
| 10 | API (specific reason) | Doctor card is a separate F12 surface; F16 has no Doctor affordance. Asserted on `DoctorEvaluator` diagnosis + `Suggest` autonomy. |
| 11 | API (specific reason) | Locking a seed goal is an F8 override-store operation; F16 has no Locked-goal toggle. Asserted on refused Set + resolved 3.0 after profile default 1.0. |
| 12 | API (specific reason) | Unlimited warning fires at add-time; F16 Set Goal calls it, but the persisted one-time flag is Core state with no UI indicator. Asserted on first=true / repeat=false. |

No UI was blocked by MCP or desktop; the API tier is used where the assertion has no F16 affordance.
