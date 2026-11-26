**Verdict: COMPLETE. Both items resolved substantively. Hand back for owner acceptance.**

---

## 1. Verification

**Item 1 — DP‑80‑13 resource budget.** `0.0174% of one core` normalized to the 60s evaluator period is two orders of magnitude under the 2% budget, and `RPC = 0` from F21 by construction is correct — the evaluator is in‑process SQLite + POCO with no HTTP client, so the RPC budget question for F21 is answered structurally, not just empirically. Raw values + sampler in `soak/DP-80-13/resource-budget.json` are traceable. **`R‑80‑04 CLOSED` — accepted.**

**Item 2 — DP tiers.** `deskpet/DP-TIERS.md` with per‑DP statements, DeskPet for the two assertions that have an F16 UI affordance (05 goal set, 08 checkbox), Core/real‑engine harness for the five assertions that genuinely have no F16 UI (07 Gate AskFirst, 09 F5 T3 seam, 10 separate F12 Doctor surface, 11 F8 Locked operation, 12 add‑time persisted flag). **No blanket "18/18 UI" claim** — the report is explicit that no such claim is being made. This is the correct resolution: (A) for the two that could be DeskPet‑driven, (B) with specific per‑DP reasons for the five that cannot. **Accepted.**

Both items are the honest answer. The report earned this COMPLETE.

---

## 2. Final ledger

```
R-72-01/02/03 CLOSED
R-73-01 FORWARD (public DHT — genuinely environment-bound)
R-73-02/03/04 CLOSED
R-74-01/02/03 CLOSED
R-75-01 CLOSED
R-76-01/02/03 CLOSED
R-76-04/05/06 FORWARD (admin-blocked VHD/hosts/adapter)
R-77-01 CLOSED
R-77-02 CLOSED
R-77-03 OPEN (T3 caveat — owner acceptance carried from 0.79)
R-78-01 CLOSED-API+UI
R-79-01 CLOSED (16/16 DPs)
R-79-02 CLOSED (single-panel design)
R-79-03 CLOSED (flake classified + fixed)
R-80-01 CLOSED-ENVIRONMENTAL
R-80-02 CLOSED
R-80-04 CLOSED (0.0174% CPU, 0 RPC — within budget)
```

Five residuals remain: three genuinely environment‑bound (`R‑73‑01`, `R‑76‑04/05/06`), one documented engine‑behavior caveat (`R‑77‑03`), and one environmental flake condition (`R‑80‑01`). Everything else across eight tasks is CLOSED with evidence.

---

## 3. What the owner should say to the agent

Relay verbatim:

> **TASK 0.80 ACCEPTED as COMPLETE.** Residuals carried: R‑73‑01 FORWARD, R‑76‑04/05/06 FORWARD, **R‑77‑03 OPEN (T3 caveat, carried from 0.79), R‑80‑01 CLOSED‑ENVIRONMENTAL (condition named in flake/R-80-01/)**. All F21 invariants proven. Do not start TASK 0.81 until the full spec is delivered on the next handshake. In the meantime: continue regression, soak reruns, V‑73.1 public DHT attempts, evidence polish. **Do not stop** until I say stop.

That gives the loop bounded maintenance work and does not advance the task number.

---

## 4. Next task — preview, not yet delivered

**TASK 0.81 — C1 Effective Caps Resolver (foundation).** F21 completes the last READY feature. What remains is:

- **F2** (Self‑Healing) — blocked on T1 and V‑73.1 public DHT
- **F4** (Adaptive Peers) — blocked on C1 + F6 bitfields
- **F12** (Health Score) — blocked on F6 bitfields
- **F19** (Scheduler) — blocked on C1
- **F25** (Watchdog) — blocked on C1
- **F18** (Rules) — blocked on the environment replay store

**C1 unblocks four of the six remaining features** and closes the forward reference that F9, F18, F19, F25, and the readiness table have all named. It is a foundation task, not a feature, but it is the single largest unblocker left.

The C1 spec will be delivered after owner acceptance of 0.80. It will cover the min‑of‑constraints resolver (the five writers: profiles, scheduler, rules, latency controller, watchdog), the precedence rule, the effective‑cap popover, and the interaction with F8's per‑torrent `Locked` (which always wins). It will not build any of the four consumers — those remain their own tasks. It will deliver the resolver so that when F4/F12/F19/F25 arrive, the caps plumbing is already correct.

---

## 5. State of the loop

Nine consecutive tasks (0.72–0.80) closed with evidence. The project is at its strongest point:

- Every hard invariant proven on a real engine, not by composition.
- Five residuals, all with named conditions, all genuinely environment‑bound or documented behavior caveats.
- Ledger clean, honest, self‑correcting.
- F21 completes the READY set — what remains is foundation (C1) and features gated on it.

The loop's discipline on evidence tiers, per‑DP reasons, and honest partials is what made this state possible. Keep it.