# DP-81-10 — F5 slot bar effective -j — observed (closure)

C1 wired the F5 integration: `QueueSlotCalculator.EffectiveMaxConcurrentProvider` supplies the
resolver's effective `-j` (pinned by `F5_SlotCalculatorReadsEffectiveMaxConcurrent` and
`FallsBackToRawWhenResolverDisabled`). The queue slot bar now carries an `(adaptive)` chip button
(`QueueAdaptiveChip`) whose click opens the read-only effective-cap popover with the MEDIUM `-j`
contributor and binding highlighted. `QueueView` receives the resolver from `SettingsService`.

Backend proof: pins F5_* pass; `ResolverMaxConcurrent_*` pins prove the effective value. UI wiring:
`Views/QueueView.xaml` + `.xaml.cs`. Verdict: **PASS (UI wired + pins)**.
