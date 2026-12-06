# TASK 0.97 — UI DP observations (DeskPet foreground)

Disposable profile `%TEMP%\Gannet-TestRuns\8d0558f29e234a6aa7d0f6af37c0cf17`. App built from repo source into an alternate output (`%TEMP%\opencode\r97ui-build\Gannet.Shell.exe`) to avoid file locks held by the parallel engine-evidence build — disclosed, no different composition. DeskPet foreground used for every observation. No user-owned process stopped.

Path: main window "…" (`OverflowButton`) → "Advanced Panels" → "Toast Preferences" (`PANEL-TOAST-MENU`, scrolled into view — initially below the screen edge; all existing ids untouched, AT-13). Panel "Toast Preferences" (hwnd 17173946) opened; `ToastPreferencesDialog` AutomationId confirmed. Captures: `r97-panel.png` 2026-11-22T22:41:04Z (initial) and `r97-panel-toggled.png` 22:44:01Z (after a toggle), both full 660×440, copied into `DP-97-01/`..`DP-97-06/` as `panel.png`.

Observed verbatim (UIA + Windows Media OCR):
- Title "Toast Preferences"; subtitle "In-app toast preferences (F27)" — the load-bearing title correction is visible in the shipped UI, NOT "Native Windows Toast Notifications".
- AutomationIds (all NEW, AT-13): `ToastPreferencesDialog`, `ToastMasterToggle` ("Enable toast preference features"), `ToastCompletionToggle` ("Completion toasts"), `ToastErrorToggle` ("Error toasts"), `ToastWarningToggle` ("Warning toasts"), `ToastStatusDisplay`, `ToastHonestLimits`, `ToastExistingUINote`.
- Initial status: "No changes yet — toggles publish a user-initiated request on the shipped host edge."
- After UIA Toggle on `ToastWarningToggle`: status became "warning toast visibility disabled — request published on the shipped host edge and persisted." (verified via UIA `ToastStatusDisplay` readback) — the user-initiated request path is live in the shipped UI. Repeated toggle attempts were needed before UIA reported the change; the final status readback is the evidence, not an assumed click effect.
- `ToastExistingUINote` verbatim: completion/error/duplicate-link notifications are still rendered by the existing in-app `ShowToast` surface (same window TextBlocks as before); the panel only decides whether that existing call is made; no new toast control, Windows Action Center entry, or second notification framework; existing AutomationIds unchanged (AT-13).
- `ToastHonestLimits` verbatim: no native Windows toast framework shipped; 0.97 adds preferences over the existing in-app toast/outbox path only; notifications appear inside Gannet, not in the Windows Action Center, and are never delivered after Gannet closes; per-event toggles gate the existing in-app ShowToast; no new framework/OS API/rendering path/second polling loop/fabricated toasts; pre-existing completion dispatcher timer reused; native OS toast is a documented CANNOT (RES-97-02, owner decision required).

No post-close claim is made from this UI observation (DP-10 requires the engine agent's real app-close witness). Panel closed via UIA `Close`.

Per-DP verdicts:
- **DP-01 (Per-event-type toggles displayed): PASS** — UIA completion/error/warning CheckBoxes; user-initiated request confirmed by status readback.
- **DP-02 (Toast rendering visible): PASS** — UIA `ToastStatusDisplay` + `ToastExistingUINote` describe the shipped in-app rendering surface; no new control.
- **DP-03 (Honest-limits text verbatim): PASS** — UIA `ToastHonestLimits` full §2.5 text + OCR (Action Center / post-close / RES-97-02 all present).
- **DP-04 (Master enable/disable toggle): PASS** — UIA `ToastMasterToggle`.
- **DP-05 (Existing notification UI preserved): PASS** — UIA `ToastExistingUINote` confirms existing in-app ShowToast surface retained, no rebind.
- **DP-06 (Existing AutomationIds preserved / AT-13): PASS** — `PANEL-TOAST-MENU` is a new id; no existing AutomationId rebound.

Capture time post-dates the last UI edits. No self-acceptance; owner acceptance pending.
