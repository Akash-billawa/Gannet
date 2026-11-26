# DP-81-15 — Settings Effective column click-through — observed (closure)

`Views/SettingsView.xaml` now has an "Effective" column with a `View` button
(`SettingsEffectiveBtn`); its click handler opens the read-only effective-cap popover with the
current effective values, ranked contributors and binding highlighted. No editable controls are in
the popover; per-torrent context is informational. `SettingsView` holds the `SettingsService` whose
`CapsResolver` supplies the data. Verdict: **PASS (UI wired)**.
