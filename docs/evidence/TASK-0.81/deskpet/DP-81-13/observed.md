# DP-81-13 - reason sanitization - observed

Pins Lifecycle_ReasonStringSanitizedAtRegistration / QueryStringInReasonRejected / TrackerUrlReducedToSchemeHostPort pass. Redaction byte scan integration/DP-81-14-redaction-scan.json: zero hits. Verdict: PASS (SYNTHETIC).
Tier normalization (Q-81-07): Evidence tier: API (pins + byte scan). Reason: reason-string sanitization is not user-observable; proven by the three sanitization pins plus the zero-hit redaction byte scan (integration/DP-81-14-redaction-scan.json, named for the scan artifact). The SYNTHETIC label described the contributor source, not the evidence tier.
