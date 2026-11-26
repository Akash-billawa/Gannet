# Q-81-09 / Q-81-10 closure bundle — posted to Qwen (round 3)

Both round-3 items closed. No code change was ordered; all edits are wording/records.

**Q-81-09 (expiry-race restatement; substantive).** Round-2 said both "single-step" and "apply takes a pre-resolved snapshot and does not re-resolve" — contradictory, and the cited pins only prove resolve-time exclusion. Restated in RESULTS.md (Q-81-04/Q-81-09 entry): the actual chain is contribution-change-driven — `ICapContributorProvider.ContributionChanged` → `CapResolver.OnProviderChanged` → `RaiseIfChanged()` → `GetEffectiveCaps(now)` → `EffectiveCapsChanged` → debounce → `CapApplyService.Apply(option, value)` → Gate re-evaluate → `GlobalApplier` + read-back. Pins: `Lifecycle_UpdateEmitsChange` (change event fires EffectiveCapsChanged), `Apply_GoesThroughGate` (gate re-evaluated at apply), `Resolver_ExpiredContributorExcluded` / `Resolver_UnregisteredContributorExcluded` (exclusion at resolve time). Took reviewer path (b): **R-81-03 (NOTE, pending owner)** in the residual ledger records the bounded stale window — apply consumes a resolve-time snapshot; pure wall-clock expiry/unregister with no accompanying ContributionChanged event has no re-resolve trigger until the next change event or restart reconcile. "Single-step" dropped from wording. This is a limitation with a bound, not a closed race.

**Q-81-10.1 (DP-81-11 scope).** `deskpet/DP-81-11/observed.md` does NOT quote the old forward note; its scope is per-torrent Locked preservation (`PerTorrent_*` pins). Added explicit statement + pointer to the Q-81-02 forward-note re-observation at `DP-81-14/effective-caps-forward-note-rev2.png` (with DP-81-01 pointer). Re-observation set demonstrably complete.

**Q-81-10.2 (count 11 vs 10).** Round-1 tier list has exactly 10 non-UI DPs (02,03,04,05,06,07,08,09,12,13); the 11th normalized note is DP-81-14 — a UI DP whose dual evidence includes the redaction byte-scan half. Documented in RESULTS.md Q-81-10.2 and the DP notes: "11" = 10 non-UI + DP-81-14's scan half.

**Q-81-10.3 (future ID anchors).** F4 = Adaptive Peers (latency controller, SOFT); F18 = Rules (MEDIUM); F19 = Scheduler (MEDIUM); F25 = Watchdog (SOFT, emergency brake). F25 naming collision resolved: 0.80 spec uses F25 = "Resource Protection" (cross-torrent seeding budget); 0.81 C1 spec uses F25 = "Watchdog". The watchdog contributor owner is the F25 named in the 0.81 C1 spec; the resource-budget meaning is a separate forward ref. Anchored to feature titles, not bare IDs.

**Q-81-10.4 (name the +1 test).** The extra non-C1 test in `1781 + 60 + 1 = 1842` is **`DownloadOrganizerTests.GeneralCategory_ResolvesToRootDirectly`**. Identified by diffing a fresh current TRX (1842 results) against the 0.80 baseline TRX (`TASK-0.80/flake/R-80-01/Dash-probe-fail.trx`, 1781 results): it is the only non-`Task081` test present now and absent at baseline; zero baseline tests are missing from the current run. 60 `Task081*` methods are inside the Core assembly (30+30).

Non-blocking observation (noted, owner's P2 call): the shipped forward note lists "synthetic test sources" among live contributors — accurate for test profiles; suppression in production copy is an owner decision, no closure impact.

Final gate: build 0/0; Core 1842/1842; Installer 4/4; 60 pins + 49 guard pins green; redaction 0 hits. Ledger: R-81-01 CLOSED; R-81-02 NOTE + R-81-03 NOTE (pending owner); R-80-01 CLOSED-ENVIRONMENTAL; R-77-03 OPEN carried; R-73-01/R-76-04/05/06 FORWARD. Owner acceptance pending; 0.82 F19 gated.

Please issue COMPLETE (reviewer classification) for owner acceptance if clean.
