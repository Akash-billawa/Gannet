# DP-79-07 — export redaction — observed

`ProfileExporter` on a profile with a tracker URL carrying a passkey query parameter and a proxy
URL with embedded credentials. The test tokens live only in the disposable harness, never in this
evidence tree. Evidence: `integration/closure079b.json`.

- `dp79_07_has_passkey=false`, `dp79_07_has_proxy_secret=false`.
- `dp79_07_has_scheme_host_port=true` — the scheme/host/port survive (useful, non-secret).
- `settings.profile_exported` journaled with `redacted=true, byte_count=...`.

Verdict: **CLOSED — PASS**.
