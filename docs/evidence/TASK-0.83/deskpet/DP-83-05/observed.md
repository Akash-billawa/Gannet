# DP-83-05 — Dry-run toggle

Tier + reason: **API** with a specific reason — the dry-run suppression contract is verified by pins (R-83-47 `Rules_DryRunNoEffects`), and the checkbox affordance exists on the panel. The pure evaluator returns no CapContributions and no side effects when DryRun=true; the Shell checkbox sets the VM's DryRun and the service's ruleset. DeskPet confirmed the "Dry run" checkbox is present and interactive on the panel (screenshot in DP-83-01).

Verdict: **PASS** (API + affordance). The pure-function nature makes a real-engine "no effect" observation equivalent to the pin assertion (no action, no contribution); no affordance-level state beyond the checkbox is observable, hence API tier is the honest choice.

Timestamp: 2026-11-22. Mode: foreground.
