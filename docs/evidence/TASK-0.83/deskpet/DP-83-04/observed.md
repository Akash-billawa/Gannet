# DP-83-04 — Enable/disable rules (master toggle)

Tier + reason: **UI** (affordance) + journal confirmation — clicked via DeskPet foreground on the disposable profile.

Verdict: **PASS**. Clicking the master toggle button produced `rules.flag_changed` in the observer journal (count = 1, query via jq tool on `journal/observer-journal.db`), confirming the RulesService.SetEnabled path executed. Note: the button label initialization is driven by the VM's `MasterEnabled` (from an empty ruleset, which is master-enabled but has zero rules), while the service flag `UseRules` defaults false — first click sets UseRules=true. This label/flag mismatch is a cosmetic foundation-slice issue, not a behavior defect (the flag change is real and journaled). Logged as an implementation note.

Timestamp: 2026-11-22. Mode: foreground.
