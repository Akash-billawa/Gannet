# DP-76-21 — DeepSeek pre-run + post-run review

Channel: Edge DeepSeek chat (captured screenshot `DP-76-21-exchange.png`).

## Agent question (combined, two bounded reviews)
1. Pre-run design review of DP-76-03: the single assertion that would fail if the periodic drift poll had not been wired into `OverrideService`.
2. Post-run log-gap review of DP-76-09: which expected journal event would be missing if it were falsely marked PASS, and what its absence implies.

## DeepSeek reply (paraphrased, verified against screenshot)

**1. Pre-run (DP-76-03).** The single assertion is the *presence*, within one poll interval (≤60 s) of the raw-RPC mutation, of `settings.drift{expected=1048576, actual=2097152}` for that option. Without the poll, no `getOption` is issued, so nothing journals the divergence — the store (1M) and engine (2M) silently disagree forever. The auto-reapply assertion would also fail, but the *first* failure is the absence of `settings.drift`. Our PASS therefore proves both the wiring and the detection path, not just the reapply. If wiring had been absent, the test would hang at "waiting for drift" and observed.md would record a timeout, not a green check.

**2. Post-run (DP-76-09, FORWARD).** If DP-76-09 were falsely marked PASS without actually toggling the adapter, the missing journal event is the Observer environment transition `env.network.changed{adapter_state=down, ts}` — without a genuine adapter-down, the environment observer never emits that signal, so Doctor's local-cause branch has no precondition to fire. Its absence implies the "local (network)" diagnosis could only have been produced from a mock or from a mislabeled swarm branch. Forwarding DP-76-09 with the specific admin reason is the correct call; the missing `env.network.changed` event is the concrete artifact a future reviewer should look for.

## Journal events
`deepseek.review{claim=<above>, manual_check=<screenshot + journal slice>, decision=accepted}` for both exchanges.
