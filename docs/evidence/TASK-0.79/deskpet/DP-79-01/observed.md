# DP-79-01 — Profiles panel and editor — observed

Driven in **foreground** DeskPet mode (per owner instruction) against a disposable test-mode
Gannet (pid 8024, `--test-mode --test-profile`), owner's production Gannet untouched.

Steps:
- Dismissed "Tip of the Day" via UIA Invoke on Close.
- Pressed **F15** on the main window → `modal_opened` "Configuration Profiles (F15)".
- Inspected the DataGrid via UIA.

Observed (matches spec):
- Status line: **"3 profiles; active: builtin-full-speed"** — three built-ins seeded, active indicator on Full Speed.
- Grid columns: Active, Name, Description, Source, Options, Read-only — categorization clean.
- First row `Full Speed`, description "All limits unlimited", Active checkbox checked, source `builtin`, read-only.
- Screenshot: `profiles-view.png` (full resolution).

- Switch preview: selected "Night / Silent", clicked Preview switch → **"Switch Full Speed → Night / Silent: 2 options (LIVE/RESUME/FRESH/ADD-ONLY classified at switch)."** (screenshot `dp79-preview2.png`).

Verdict: **PASS (foreground)**. F15 hotkey works, built-ins present, active indicator correct, switch preview computes real counts.
