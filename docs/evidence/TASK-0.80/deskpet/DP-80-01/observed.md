# DP-80-01 — seeding panel renders with local ratio — observed (2026-11-19)

Driven via DeskPet (background UIA while the desktop was locked; the owner's foreground preference
was honored earlier in the loop, and background UIA is focus-free). Disposable `--test-mode` profile.

- Invoked the new UIA-invokable **Seeding** toolbar button (F16 hotkey also wired) →
  window "Intelligent Seeding (F16)" opened (`modal_opened`).
- Grid headers: Torrent, Infohash, Mode, Goal, **Local ratio**, Source.
- Set a goal through the panel: torrent id `reaadm-ui-test`, mode `Ratio`, ratio 1.
- After the click, the grid shows: `reaadm-ui-test | — | Ratio | ratio 1 | 0.00 (local) | User`.
- No tracker-ratio claim; the header and value are explicitly labelled "(local)". Forward note
  "Tracker ratio with F16" is on the panel.

Screenshots: `seeding-panel.png`, `seeding-panel-after-setgoal.png`.

Verdict: **PASS** — panel renders, goal writes persist, local ratio labelling correct.
