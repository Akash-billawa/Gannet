# DP-78-01 — Settings tab renders and reads back — observed

Driven **fully in background** via DeskPet (zero focus theft, zero cursor movement), against a
disposable test-mode Gannet profile (pid 32508, `--test-mode --test-profile ...0779`, owner's
production Gannet at `C:\Program Files\Gannet` untouched).

Steps:
- Dismissed "Tip of the Day" via UIA `InvokePattern` on the Close button.
- Pressed **F14** on the main window (hwnd 9175248) → `modal_opened` "Live Settings (F14)" (hwnd 4785106).
- Inspected the Settings DataGrid via UIA.

Observed (matches spec):
- Status line: **"Read back 120 options."** — read-back committed on open.
- Grid columns: Category, Option, Value, Source, Class, Badge, Edit — categorization clean.
- First row `allow-overwrite` shows Value **"(unset)"**, Source **"Default"**, Class **"ADD_ONLY"**,
  Badge **"applies to new downloads"** — missing key = unset, source chip, and new-downloads badge
  all present.
- Screenshot: `settings-view.png` (full resolution).

Verdict: **PASS (background)**. This is the UI leg DeepSeek listed under R-78-01 — proving the
full background UI path works and R-78-01 is a scheduling constraint, not a technical impossibility.
