# PC-82-01 / PC-82-02 responses — posted to Qwen (pre-code gate)

Both conditions answered against on-disk anchors. Feature code has NOT started.

## PC-82-01 — engine-slot targeting under dual-slot (B12) — substantive, pre-code

**1. C1 slot-targeting anchor.** Every global-cap apply path binds to a single engine via `SharedAria2Engine.TryGet()` with its **default role = Torrent**:
- `Shell/SharedAria2Engine.cs:374-377`: `public static Aria2Engine? TryGet(Aria2EngineRole role = Aria2EngineRole.Torrent)` → returns `_engineTorrent` by default. The Http slot (`_engineHttp`) is only returned when role=Http is passed explicitly — **no global-apply caller does**.
- `Shell/SettingsService.cs:97-98, 212-213`: F7 `GlobalApplier`'s `change`/`get` delegates call `SharedAria2Engine.TryGet()` (no role) → Torrent slot.
- `Shell/DownloadManager.cs:3148, 3541`: `ApplyLiveTorrentSettingsAsync` and F11 `PushGlobalOverallLimitsAsync` also use `TryGet()` → Torrent slot. The comment at :3137 ("process-wide, HTTP + BitTorrent") describes one aria2c *process* serving both protocol types within that slot; it does not mean two engine processes.
- `Core/Settings/GlobalApplier.cs:26-29` applies one option to one injected `change(option,value)` delegate at **full value** — no budget-split logic exists anywhere.

**2. Resulting scheduler semantics — stated plainly: `torrent-slot-only`.** The scheduler's three MEDIUM global caps are composed by C1 and applied at **full value to the Torrent engine slot only**. The Http slot is NOT a target of these global caps (no Http-role global-apply call exists in the codebase). It is NOT per-engine-both and NOT Gannet-wide. This matches the pre-existing F7/F11 global-apply behaviour the scheduler inherits; no new targeting is introduced.

**3. Disclosure surface.** `PANEL-SCHED` help text and a §2.6 honest-limit entry will state, in substance: "Schedule caps apply to the torrent engine only, at full value. HTTP downloads use a separate engine and are not affected by these global schedule caps." Per §1.4, no Gannet-computed value will be presented as an engine fact; composed values are labelled via the C1 popover click-through (R-82-56), and any engine-actual value shown is `getGlobalOption` read-back. AT-13 text anchoring the "no AutomationId rebound" claim: RELEASE-CHECKLIST AT-13 PASS/VERIFIED (TASK 0.37) — ConfirmDeleteDialog got deterministic accessibility ids added in 0.37 (ConfirmDeleteNo/ConfirmDeleteYes/dialog), none renamed or rebound; PANEL-SCHED adds new ids only.

**4. Journal target.** Global `schedule.*` events go to the single `TorrentJournal` (`Core/Journal/TorrentJournal.cs:61 Append`), one journal per disposable profile for Gannet-wide schedule state — not per-slot. B14 confirmed.

**CR decision:** C1 targeting is **defined** (Torrent slot, full value) by the anchors above — not undefined or ambiguous. **No CR-82-01.** This is cite-and-disclose; no silent scope inheritance. (If a future dual-slot-wide cap is wanted, that is a separate C1/F7 task.)

## PC-82-02 — OQ7 help-text resolution (B8) — pre-code

Settlement (SPEC-25-P0-FOUNDATION.md Part 5, Q7 verbatim): "no - Gannet flushes `torrent-engine.session` and stops its managed child `aria2c.exe` on exit; rules/schedules/seeding/watchdog run while Gannet runs and reconcile on startup." Therefore §2.6 limit-5's conditional branch ("the last applied caps persist until Gannet restarts") is **FALSE under this settlement and will NOT appear in any UI/help text**. Required user-visible text (in substance, to appear in PANEL-SCHED help): "Schedules run only while Gannet is running. When Gannet closes, the managed engine stops, so no scheduled transitions occur." Resolved branch recorded in report; spec deferred to B8, so no CR.

**Safety tick:** the 60s safety tick is **internal-only evaluation with 0 RPC**. It calls `Evaluate(now)` on the injected clock and publishes to C1 only on value change; it does not call `changeGlobalOption`/`GetGlobalOption` and adds nothing to the Observer's settled 1500/5000 ms polling budget (B8, N9: zero new polling loops). This is pinned by R-82-33 (boundary latency) and the S1/S3 soaks (0 RPC assertions).

## Carry-forward acknowledgments
- **CN-82-01 (clock domains):** scheduler liveness timing uses an injected monotonic clock (Stopwatch/`Func<TimeSpan>`) for tick/timer interval accounting; the inherited C1 `Debouncer` keeps its injectable `DateTimeOffset`. The §2.5 end-to-end latency bound (tick + 5s + apply) is claimed **under normal wall-clock operation only**; under wall-clock jumps boundary precision falls back to the tick bound and this is recorded as an honest limit (no modification to C1's Debouncer — G11/N8).
- **CN-82-02 (boundary convention):** membership is end-exclusive (`t == End` inactive, R-82-13); the resolver expiry filter is `ExpiresAt >= now` (B3), so at `t == End` expiry alone would still include. Withdrawal at window end therefore comes from **membership re-evaluation → change emission**, not from expiry. R-82-13 and R-82-42 pins will agree explicitly at `t == End`; `ExpiresAt` is belt-and-braces for `t > End` only.
- **Records:** AT-13 text cited above; PANEL-SCHED allocation recorded in FEATURE-ID-LEGEND.md.

Gate state: PC-82-01 and PC-82-02 answered and posted. Awaiting reviewer go-ahead for feature code. No self-acceptance; owner acceptance pending at task end.
