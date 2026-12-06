All evidence is gathered. No deskpet calls were made (as you asked) — everything below comes from the session transcripts, read-only DB queries, and read-only file checks. Here's the complete list.

# DeskPet — issues found across the sessions

**Sources reviewed** (all `C:/REA/Gannet`, project `bbd9b558…`): the six sessions in your screenshot — "Gannet sandbox test 9" (`e4a0c70c0…`), "gannet-sandbox-test-9.json session" (`e49cda292…`), "gannet-sandbox-test-9 JSON session" (`e49a418d…` / `e4918234…`), "Readm sandbox test 9 session" (`e48f6b06…`), "gannet-sandbox-test-9-session-2" (`e48ded60…`) — plus the DeskPet monitoring sessions (`e53350d6…`, `e515abed…`), the two "deskpet terminal window check" sessions (`e5d20441…`, `e5684237…`), and the backlog/FF-0017 sessions (`e571ff5a…`, `e51459be…`).

---

## A. Daemon / service lifecycle (reliability)

1. **Daemon dies repeatedly and ties its lifetime to the launching shell** — "the daemon died with its shell"; had to be relaunched **detached** multiple times; "Pipe is broken" on `deskpet_interact`; PID kept changing; companion showed "disconnected" each time.
2. **Packaged `DeskPet.Core.Daemon.exe` is framework-dependent and cannot find the .NET 8 runtime** — apphost fails to launch even with `DOTNET_ROOT` set; only `dotnet exec <dll>` worked.
3. **Daemon executable undiscoverable** — when it died, the agent "can't find `DeskPet.Core.Daemon.exe` anywhere on disk to restart it" (had to dig for the `dotnet` host path).
4. **Daemon fully offline later** (`DaemonOffline`); MCP bridge processes left "still connected but stale" — no liveness supervision.
5. **`deskpet_diag` hangs** — returned `Error: {"status":"Error","message":"The operation has timed out."}`.
6. **"Pipe is broken." on interact** — no auto-reconnect, no preflight health check, no structured `window_gone`/`daemon_dead` error; bare IPC string.
7. **No single-instance lock / no auto-restart** — every failure required manual `taskkill` + relaunch; nothing watches the daemon.

## B. Plugin / companion telemetry

8. **`deskpet-companion.js` crashed on every plugin event** — `ReferenceError: openCodeServerUrl is not defined` (observed 14× in one session); spammed full stack traces on every `tool.execute.before/after`; companion stuck on "Idle"/stale. (Note: the file was modified today 2026-11-07 13:20 — it now declares the variable at L85 inside `createDeskPetPlugin`, so this one *may* already be patched; not runtime-verified.)
9. **Telemetry pipe dead → companion became a lie** — no heartbeat/freshness signal; nothing (human or agent) could tell DeskPet had gone silent; "Idle" displayed while it was actually broken.
10. **Auto-answer path for questions silently unreachable** — `autoReplyRecommendedQuestion` / `recoverRecommendedPendingQuestions` depend on the crashing event pipeline; the "auto-submit Recommended" feature can never fire if the handler throws first; no fallback, no error surfaced.
11. **Plugin auto-launches the daemon on OpenCode start with no consent/visibility** — `ensureDeskPetCompanionRunning()` fires on `setImmediate`, silently swallows all errors (`catch {}`), and starts UI processes the user never asked for this run.
12. **Plugin launches daemon/UI by searching `DESKPET_BRIDGE_EXE`/`DESKPET_DAEMON_EXE`/`DESKPET_UI_EXE` env vars or disk search** — undocumented discovery; fails silently.

## C. MCP bridge / tool catalog

13. **DeskPet MCP server was killed mid-session and OpenCode does not respawn it** — "the deskpet namespace dropped from the catalog"; the rest of the session had **no DeskPet tools at all**; the agent had to fall back to polling OpenCode's DB/file watchers (violating its own "do not poll" instruction).
14. **Stale bridge processes accumulate** — "the earlier MCP bridge processes are still connected"; no dead-process cleanup; bridge↔daemon coupling undocumented.
15. **Catalog instability** — `search({namespace:"deskpet"})` returned items, later returned `byNamespace: []`; "DeskPet tools can't be re-attached to this session."

## D. OpenCode integration (`deskpet_monitor` / `deskpet_diag` / sessions)

16. **CLI-created sessions are invisible to DeskPet** — `opencode_status` returns `integrationHealth: "no_session_found"` even though `databaseAvailable: true` and the session exists in the DB; DeskPet only tracks desktop-app sessions. (The inverse is ALSO broken: `opencode run --session <desktop-session>` → "Session not found" while DeskPet sees it fine.) **No working control/monitor channel spans both session types.**
17. **Self-contradicting payload** — the *identical* session record appears twice in one response with different truths: `activeSession: "Usage Limit", HasError: true` vs `recentSessions: "Idle", HasError: false` (same `TimeUpdated`, same token counts). Another: `activeSession: "Thinking... 35%"` vs `recentSessions: "Idle, ProgressPercent: 0"`. Consumers can't know which is true.
18. **`opencode_wait` success semantics are inverted/ambiguous** — returned `satisfied: true, reason: "error"` for a hard target failure (a caller reading only `satisfied` treats failure as success); later `satisfied:false, reason:"timeout"`; `integrationHealth:"connected"` even while the target sat in a hard error state. **`nextAction` text flip-flops between calls** (`resume_wait_with_state_token` ↔ `inspect_error_then_continue_monitoring_until_user_stops`).
19. **`no_session_found` has no remediation path** — no reason given (client mismatch), no attach instructions; meanwhile the same response lists other sessions as usable — bait that invites interacting with the wrong session.
20. **`opencode_wait` has a ~20s soft timeout** — hours of re-arm loops (18+ minutes at usage-limit, no change); `CompletionEvidenceConfirmed` never flips; no state-change diffing.
21. **Monitoring is token-huge** — one watch session burned **385k input tokens** just re-reading full status JSON; no `known_state`/delta/digest mode supplied by the tool (agents hand-roll normalization each call).
22. **`idle_cpu` condition → `TimeoutContinuationRequired` after 22s**; `visual_change` never fires for text-chat updates; conditions are tool-limited for real use.

## E. UIA inspect (`deskpet_inspect`)

23. **Virtualized controls are silently under-reported** — a multi-tab Windows Terminal reported as **1 TabItem** (virtualized `ListView`, 252px strip); needs a `realize_virtualized`/`ScrollItemPattern (scroll_into_view)` path; at minimum it must *warn* it's partial.
24. **Electron/Chromium/TUI apps expose nothing to UIA** — the OpenCode desktop content, the Gannet guest apps in Sandbox, Windows Terminal's TermControl: all invisible except through screenshots; DeskPet gives no clear signal of this dead-end.
25. **Stale HWNDs fail blind** — when the desktop is reorganized, the hwnd from earlier is gone; interact/inspect fail without re-enumerating windows or suggesting `list_windows`.
26. **Element IDs are not stable across inspects** — `el_240`, `el_293`, `el_275` get reassigned between calls; targeting by ID from a previous snapshot is unsafe; agents must re-match by name/bounds every time.
27. **Full-tree dumps are enormous** — `max_elements: 200/400` produces megabyte-scale JSON with className noise; no compact/diff mode.

## F. Interact / clicks / verification (`deskpet_interact`)

28. **~55% "Verified" rate** across the six sandbox sessions (158 Verified vs 189 Unverified).
29. **"Verified" fires on meaningless deltas** — MSE 0.0014 "Verified", MSE 1.0 "Verified"; `preStateHash`/`postStateHash`/`redactedCropBase64`/`suggestion` are **always null** — the verification pipeline is half-wired; MSE is raw pixel diff (caret blink = "change").
30. **"Unverified" false negatives** — actions that *worked* reported failure (e.g., "Tip of the Day" Close "unverified" but closed; a radio selected despite "unverified").
31. **No foreground/target check before acting** — keystrokes landed in the wrong app (ChatGPT captured Ctrl+A on its page text; composer text went into the wrong window) — "I can't blind-type on this machine" was the agent's own conclusion.
32. **Two inconsistent coordinate spaces in one tool** — "Region coords are true guest pixels, clicks are screen coordinates"; sessions lost many clicks to this confusion; no DPI/guest-aware transform, no calibration helper.
33. **Synthetic clicks fall through the WPF ComboBox popup** — the level dropdown in the Grabber wizard is "input-dead" to synthetic clicks; clicks landed on the *wizard beneath* and **accidentally toggled two checkboxes** ("Explore all sites within the main domain", "Don't explore parent directories") — DeskPet has no modal-input routing or post-click sanity assertion.
34. **Pixel-guessing UX** — agents resorted to ASCII-art density maps and hand-drawn ruler overlays to find a "1" glyph at guest (952,445); DeskPet offers no OCR/glyph/text-to-coordinates targeting ("click the text '1'").
35. **`press_keys` is flaky and undocumented** — `{ESC}` reported "Unverified" three times then worked ("Escape reached the guest — keys work"); `^a` was **typed literally** ("deskpet only recognizes specific tokens", undocumented); `{BACKSPACE}` recognized; `{ENTER}` → *"Target control '' is currently disabled"*.
36. **Right-click doesn't work** — `click` with `value: "right"` produced repeated "Unverified" failures in the Sandbox; no working right-click path.
37. **Strategy tiers are incoherent** — raw-coordinate mouse clicks execute as **`Tier5_KeyboardNav`**; `press_keys` runs as **`Tier7_SemanticPhysicalMouse`**; ~240 of ~270 calls used Tier5; naming lets no one audit which code path ran.
38. **`set_text` with empty selector** → error *"Target control '' is currently disabled"* `failureCategory: 4` — misleading message (it's a missing selector, not a disabled control).
39. **Batch actions silently drop items** — `actions: [click, click]` returned `batchCount: 1` with only one result; no warning, no per-item status.
40. **`set_text` goes through the clipboard (`Tier6_ClipboardPaste`)** — **clobbers the user's real clipboard** every call; never restores it.
41. **WPF topmost popups unreachable** — the FF-0014 clipboard popup survived 4+ Escape attempts via automation (including after focusing the host); undocumented limitation.
42. **~650–1100 ms per action** (avg ≈ 900 ms) and every click is a separate MCP round-trip — the 13-test manual pass needed **6 sessions**; reliability failures cascaded into continuation sessions that re-poisoned context.
43. **`failureCategory` is useless** — `0` on almost all failures, `4` for the empty-selector case; `status: 6` ambiguous; no actionable taxonomy.

## G. Visual grounding / screenshots / media (the big one)

44. **`include_visual_grounding` returns gigantic inline base64** — **474,720 chars (~475 KB) in one tool result** instead of writing `%TEMP%\deskpet\shot-*.png`, returning `{path, w, h, bytes}` (optionally downscaled WebP/JPEG) and inlining only a small thumbnail.
45. **Directly caused the fatal `airlock_error: too many media parts in one request: 65 (max 64)`** — **all six sandbox sessions died with it**. Each turn re-sends every image; the failed exports attached to each continuation carried base64 screenshots, re-counting each turn (the exported session burned **2.06M input tokens / 59M cache reads**).
46. **MSE verification is region-blind** — any pixel change (cursor blink, caret) "verifies"; popup "MSE 0.0042/0.0408" ambiguity forced full screenshots for every decision.

## H. Safety / guardrails

47. **Automation runs against the user's live profile with no backup gate** — a timed-out UI smoke left the real machine with `UseSystemProxy=True` and a **Debug-path autostart Run entry** (later cleaned up); a localization smoke considered temporarily mutating real settings (mitigated by agent, not by DeskPet); smoke harnesses had to hand-roll `settings.json` backups.
48. **No low-confidence-target abort** — uncertain clicks landed as toggles/selections with real side effects; no dry-run/confirm for `failureCategory > 0` success-ambiguous actions.
49. **No foreground-change guard** — input proceeded after focus changed to ChatGPT; no "abort if foreground window changed between inspect and act".
50. **`redactedCropBase64` exists but is always null** — privacy redaction pipeline unused; Telemetry includes raw windows/screen over the MCP pipe.

## I. API ergonomics / convenience

51. **Parameter-shape traps** — agents repeatedly used the wrong shape (the session had to "check how the previous session called deskpet_interact"); signatures aren't obvious; `coords:` vs `el_n` vs region vs screen undocumented.
52. **No "click text X" / glyph targeting** — everything is coordinates or flaky UIA names.
53. **No `wait_until_stable` / element-settled primitive** — every step = screenshot → analyze → act → re-screenshot.
54. **No diff/compact monitor mode** — see #21.
55. **Progress reporting is fake** — `ProgressPercent: 35` static; `latestActivity` stale; "Status: Thinking…" shown for Idle sessions.
56. **Companion exposes no actionable state** to other tools; nothing subscribes to real progress.

## J. Packaging / install

57. **Framework-dependent apphost broken** (see #2) — end-user install cannot start the daemon; only `dotnet exec` or manual DLL path worked.
58. **`ensureDeskPetCompanionRunning` launch order** — bridge → daemon → UI, all found by ad-hoc disk/env search; no installer, no service registration, no auto-start docs.
59. **OpenCode updates break everything** — CLI went v1.18.34 → v2.2.5 underneath the monitoring setup; flags (`--variant`, `--dir`) vanished; DeskPet/OpenCode coupling undocumented.
60. **Plugin crash invisible to the user** — OpenCode surfaces nothing; the spam lives only in stderr logs nobody watches.

## K. Session/process failures DeskPet *could* have prevented (but didn't)

61. **Continuation-by-export pattern** — the task restarted across **6 sessions**, each attaching the previous session's JSON export (with embedded base64); DeskPet's media discipline (#44) is the root fix.
62. **No compaction help** — image-heavy context blew past limits instead of being auto-offloaded (save-to-disk + thumbnail).
63. **UTF-8 blindness** — agent watchers crashed on a single `→` (cp1252 stdout); DeskPet/bridge should guarantee UTF-8 emission.
64. **Concurrent-session sabotage** — one session killed another's `Gannet.Shell` mid-build (file-lock build failure); DeskPet touches windows without any session-ownership/permit model.

## L. Not DeskPet's bugs (please don't attribute)

- Provider caps: `airlock_error` 64 media-part limit itself; DNS `ENOTFOUND opencode.ai` / `integrate.api.nvidia.com`; NVIDIA endpoint header timeouts; free-model usage limits (429) killing sessions mid-commit (FF-0017).
- OpenCode CLI breaking change v1→v2; FeatureForge stale-evidence churn; Gannet app bugs (quota day-roll, clipboard popup deletion bug) — their own defects.
- opencode.db is **3.85 GB** — an OpenCode-level scaling issue that DeskPet's giant payloads (#21, #27) contribute to, but didn't cause.

---

## The numbers

| Metric | Value |
|---|---|
| DeskPet interact actions logged (12 sessions) | ~300; **189 "Unverified" vs 158 "Verified"** |
| Sessions dying with `too many media parts: 65 (max 64)` | **6 of 6** sandbox sessions (+ 2 monitor sessions) |
| `Tier5_KeyboardNav` misuse on raw mouse-coord clicks | ~240 calls |
| Avg action latency | ~900 ms/action (650–1100 ms) |
| `no_session_found` occurrences (deskpet_monitor) | 22 (one session) |
| `Pipe is broken` occurrences | 10–17 per session |
| `openCodeServerUrl is not defined` | 14 (one session) |

## Priority fix order (to make it fast, convenient, efficient, reliable)

1. **Media discipline** — `save_to` temp-file results + downscaled thumbnails; never inline base64 by default. (Fixes the #1 killer.)
2. **Plugin ReferenceError + top-level try/catch** on every event handler; surface fatal errors to the user once, then stay silent.
3. **Structured errors + auto-reconnect** — replace "Pipe is broken"/bare strings with `{reason: daemon_dead|window_gone|target_disabled|selector_required}`; one auto-retry with re-enum.
4. **Truthful health** — `integrationHealth` reflects *target* state (`connected|target_error|no_session_found`); make `activeSession` and `recentSessions` agree; `satisfied:true` must never mean `reason:"error"`.
5. **UIA virtualization realization** (`ScrollItemPattern.scroll_into_view`) + "partial UI (virtualized)" warning.
6. **Coordinate discipline** — one DPI-aware guest→screen transform; preflight foreground check (abort if mismatch); restore clipboard after `set_text`.
7. **Real verification** — region-scoped compare against pre-crop, non-null hashes, semantic signals (control patterns/state), report `confidence` instead of binary.
8. **Guardrails** — mandatory backup+restore verify before mutating actions on user profile; dry-run mode; abort-on-focus-change.
9. **Packaging** — self-contained daemon, single-instance lock, auto-restart supervisor, install docs; companion opt-in per session.
10. **Token-efficient monitoring** — `known_state` delta mode (only emit what changed) + small digest schema.

One honest caveat: items like the plugin scope bug (#8) may already be fixed — the plugin file was modified 2026-11-07 13:20 and now declares the variable in scope. Everything else above is directly evidenced in the logs. When you're ready to test, the fastest validation targets are #1 (media), #6 (coordinates), and #29 (verification) — they account for the majority of failures. Want me to save this as `DESKPET-ISSUES.md` in the repo so it travels with the fix work?