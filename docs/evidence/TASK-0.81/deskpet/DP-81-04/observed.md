# DP-81-04 - F9 profile switch via resolver - observed

FeatureFlags.UseCapResolver defaults true; ProfileSwitcher now skips direct GlobalApplier for the three cap options and journals settings.profile_skipped_cap_resolver; F9 registers as MEDIUM via ProfileCapContributorProvider. Pins F9_SkipsDirectApplyWhenUseCapResolverTrue / F9_RegistersAsMediumContributor pass. Verdict: PASS (SYNTHETIC + pins).
Tier normalization (Q-81-07): Evidence tier: API (+ real-engine read-back). Reason: the profile-switch affordance exists in Settings, but cap-flow-through is not user-observable; proven by flag/provider pins + real-engine read-back rather than a UI screenshot.
