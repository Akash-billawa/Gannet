# TASK 0.87 — UI DP observations (DeskPet foreground)

Disposable profile `%TEMP%\Gannet-TestRuns\3180c64ce8a44d58b5648e0c97dd036f`. App built from the same shipped source but launched from an alternate build output (`%TEMP%\opencode\r87ui-build\Gannet.Shell.exe`) because the engine-evidence run held the canonical Release binary at the time — disclosed, not a different composition. PANEL-PIECE opened via "…" → Advanced Panels → Piece Priority. Captures: `r87-panel.png` 2026-11-22T06:45:44Z, `r87-panel2.png` 06:46:17Z, copied into DP-87-01…06 folders.

An initial attempt threw `NullReferenceException` in `PiecePanel.OnModeChanged` (XAML `IsSelected=True` fired during `InitializeComponent` before the VM was assigned). This was a real defect found by UI observation; fixed with `_vm is null` guards in all three handlers, rebuilt, and re-observed successfully. The diagnostic stack-trace in `OnOpenPiece`'s catch remains as improved error reporting.

Observed verbatim (OCR):
- Window title "Piece Priority & Streaming"; header "Piece Priority — Gannet estimate (Gate-routed actuation)"
- Mode selector "RarestFirst (default)"; "Stream / Preview (user-initiated)" checkbox; head/tail edits; "Preview-ready (on-demand estimate): On-demand only — click Refresh to read preview-ready for this torrent."
- Gate note: "Mode changes are Gate-budgeted (300 s cool-down, 6/day) and restart-scope; not instant."
- Honest limits verbatim, including "Strict Sequential is not available in aria2 1.37.0 and is deferred to a labelled head-heavy approximation or v2", "No reactive per-piece tuning, no background bitfield polling", "Preview engagement is always user-initiated", and the deferred-sequential disclosure.
- Post-interaction: preview toggle flipped (UIA `full_hash_delta`, outcome moved); "Refresh preview-ready" invoked → indicator changed to "Preview-ready is an estimate (bitfield or completedLength), not a playback guarantee. No background bitfield polling is performed."

Per-DP verdicts:
- **DP-01 (mode selector, default RarestFirst): PASS** — UIA `PieceModeSelector` ComboBox, text "RarestFirst (default)".
- **DP-02 (preview toggle, user-initiated): PASS** — UIA `PiecePreviewToggle` CheckBox with Toggle pattern; invoked, state moved; label explicitly user-initiated.
- **DP-03 (head/tail percent editor + validation): PASS** — UIA `PieceHeadPercent` / `PieceTailPercent` Edit controls; validation logic pinned by R-87-43.
- **DP-04 (mode badge in download list): pending real-engine row** — disposable profile has no torrent rows ("Nothing here yet"), so no live badge instance; `AutomationId=PieceModeBadge` is present in `MainWindow.xaml` and the binding pin R-87-45 passed. Real row badge covered by the engine package.
- **DP-05 (preview-ready on-demand indicator): PASS** — UIA `PiecePreviewRefresh` invoked; indicator discloses estimate + no background polling.
- **DP-06 (honest-limits verbatim): PASS** — full §2.6/D-86-equivalent F6 disclosure rendered verbatim including Sequential deferral.

Capture times post-date the last UI edits, per §6 rule.
