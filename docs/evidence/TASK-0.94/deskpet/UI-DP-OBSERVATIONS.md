# TASK 0.94 — UI DP observations (DeskPet foreground)

Disposable profile `%TEMP%\Gannet-TestRuns\13916514d3f145268266efac484baf6b`. App built from repo source into an alternate output (`%TEMP%\opencode\r94ui-build\Gannet.Shell.exe`) to avoid file locks held by the parallel engine-evidence build — disclosed, no different composition. DeskPet foreground used for every observation. No user-owned process stopped.

Path: main window "…" (`OverflowButton`) → "Advanced Panels" → "Site Grabber (F22)" (`PANEL-GRABBER-MENU`, scrolled into view — initially below the screen edge; the existing `MenuSiteGrabber` / `loc.site-grabber` entry was NOT rebound, AT-13). Panel "Site Grabber (F22)" (hwnd 26346760) opened; `GrabberUiDialog` AutomationId confirmed. Capture `r94-panel.png` 2026-11-22T19:39:22Z (full 700×560), copied into `DP-94-01/`..`DP-94-06/` as `panel.png`.

Observed verbatim (UIA + Windows Media OCR):
- AutomationIds: `GrabberUiDialog` (Window), `GrabberSeedUrlInput` (Edit), `GrabberDepthInput` (Edit), `GrabberBreadthInput` (Edit), `GrabberRespectRobotsToggle` (CheckBox "Respect robots.txt"), `GrabberSameDomainToggle` (CheckBox "Same domain only (no other-site levels)"), `GrabberMasterToggle` (CheckBox "Enable Site Grabber UI integration"), `GrabberCrawlButton` (Button "Crawl"), `GrabberStopButton` (Button "Stop"), `GrabberStatusDisplay` (Text "Ready — enter a seed URL, then press Crawl. Nothing happens on load."), `GrabberResultsList` (List "Discovered candidates"), `GrabberHonestLimits` (Text, full §2.5 disclosure).
- Honest-limits text verbatim: bounded user-initiated crawl driving the EXISTING shipped GrabberCrawler engine; no new crawler engine / download path / background polling loop; discovered media handed to normal download pipeline; scope bounded by current/other-site depth levels, MaxPages/MaxFiles breadth-equivalent limits, robots.txt respect, same-domain scoping; pre-crawl scope only, no mid-crawl mutation; no automatic crawling; no capture after Gannet closes; disallowed/out-of-scope paths never rendered in-progress.

No crawl was started in this UI observation — invocation against a real site is the REAL-ENGINE DP package's job. Panel closed via UIA `Close`.

Per-DP verdicts:
- **DP-01 (Crawl button displayed): PASS** — UIA `GrabberCrawlButton` "Crawl" (+ `GrabberStopButton`).
- **DP-02 (Scope selector displayed): PASS** — UIA `GrabberDepthInput` + `GrabberBreadthInput` + robots/same-domain toggles.
- **DP-03 (Progress display): PASS** — UIA `GrabberStatusDisplay` ready text.
- **DP-04 (Results list display): PASS** — UIA `GrabberResultsList` "Discovered candidates".
- **DP-05 (Honest-limits text verbatim): PASS** — UIA `GrabberHonestLimits` full §2.5 text + OCR.
- **DP-06 (Master enable/disable toggle): PASS** — UIA `GrabberMasterToggle` "Enable Site Grabber UI integration".

Capture time post-dates the last UI edits. No self-acceptance; owner acceptance pending.
