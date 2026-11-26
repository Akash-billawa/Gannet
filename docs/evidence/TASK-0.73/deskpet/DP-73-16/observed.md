# DP-73-16 - observed

Re-run after the Retry fix (gate refusal reason no longer hidden behind the state check).

- DeskPet: selected the Parked attempt, clicked Retry once -> state `Accepted` (first Retry allowed, gate.decision allowed=true).
- Re-selected the row (Refresh clears selection), clicked Retry again within the 300 s gate cool-down.
- Card status: **"Retry refused: cooldown-active"**; no engine call made.
- Journal: `gate.decision{action=retry, allowed=false, reason=cooldown-active}`.
- Result: **PASS (live)** — screenshot `retry-cooldown-live.png`.
