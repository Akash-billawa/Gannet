# TASK 0.83 — Q-83-11 UI re-observation (post-edit)

The Add-rule button was removed and an authoring note added AFTER the original DP-01/04/05/07/08
observations. Re-observed with DeskPet foreground on a fresh disposable profile
`%TEMP%\Gannet-TestRuns\254290be67134e2ebc6a0d206891f6dd`, launched 2026-11-22 after the edit.

Screenshot: `C:\Users\Akash\AppData\Local\Temp\opencode\rules-panel-postedit.png`, copied into each
affected DP folder as `panel-postedit-20261122.png` (DP-01/04/05/07/08). Captured 2026-11-21T22:31:11Z.

Verbatim authoring note (now the disclosure surface for the no-editor limit):
"Rules are authored by editing the ruleset store file (no in-app editor in this slice)."

Also verbatim on the post-edit panel:
- Title: "Rules - condition → action (every effect through the Gate or C1)"
- Safety banner: "Rules never delete payload files. Private-torrent rules default to Ask-first."
- Help text: "Rules are authored by editing the ruleset store file (no in-app editor in this slice). Rules never delete files. An absent or stale fact is Unknown (never a permission). Private-torrent and unknown-privacy rules require Ask-first."
- Buttons present: "Disable rules", "Dry run", "Effective caps"; NO "Add rule" button (removed).

Verdict: **PASS** — post-edit UI observed; authoring note verbatim; no dead affordance.
