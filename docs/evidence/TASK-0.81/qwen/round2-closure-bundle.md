# Q-81-01 … Q-81-08 closure bundle — posted to Qwen

All 8 round-2 items executed. Q-81-02 was the only edit-bearing item; the rest were evidence/wording/records.

**Q-81-01 (unit provenance, substantive).** Three paths now disambiguated in `RESULTS.md` Qwen-log + `bundle.md` V-81-07:
(a) Resolver/live path = raw bytes — `integration/live081.json` has `composed_upload=1000000`, `engine_upload_readback="1000000"` (decimal string, no suffix); the spec's "1M" is a label for 1000000 bytes, not a string sent through normalization.
(b) F7 settings-string path (separate, pre-existing) — `OptionValueNormalizer.ParseBytes("1M")=1048576`; pin `ProdWiring_NormalizationClassifiedAsAppliedNormalized` (Task075Tests) classifies a "1M"→"1048576" read-back as `applied_normalized`. NOT the live081 path.
(c) Popover display-only — `EffectiveCapsPopoverViewModel.Format` renders `v.ToString()`, never "1M", so no user-facing collision. Fix: RESULTS wording corrected; no code change needed for (a)/(c).

**Q-81-02 (stale forward note, substantive; only edit).** `EffectiveCapsPopoverViewModel.ForwardNote` corrected and rebuilt (0/0):
"Live contributors: user-explicit (HARD), active profile (MEDIUM), synthetic test sources. Latency is already handled (ignored for -j). Future contributors appear when their features ship: latency controller (F4), rules (F18), scheduler (F19), watchdog (F25)."
Live-vs-future inventory — LIVE: user-explicit HARD, active profile MEDIUM, synthetic test sources, latency-ignore rule. FUTURE (genuinely unbuilt): F4 latency controller, F18 rules, F19 scheduler, F25 watchdog. F16 shipped in 0.80, no longer forward-referenced.
Re-verification: 60 pins + 49 guard pins re-run green; DeskPet re-observed on a fresh disposable `--test-mode --test-profile` profile — screenshot `deskpet/DP-81-14/effective-caps-forward-note-rev2.png`; verbatim text + verdict in `deskpet/DP-81-14/observed.md`; DP-81-01 note updated to point at the corrected observation.

**Q-81-03 (convergence "1 apply, RPC 0").** `integration/DP-81-07-convergence.json` now declares harness scope: pure Debouncer emit-decision test with injectable clock, no engine call → `rpc_bytes=0` by construction; the "1 trailing emit" is `ShouldEmitAfterStability()==true`, not an engine mutation. Real-engine mutation proof: `integration/live081.json` `caps.applied_events=1`, readback `1000000`.

**Q-81-04 (resolve→apply expiry race).** Single-step architecture stated in RESULTS: `CapApplyService.Apply` takes a pre-resolved `(option, value)` snapshot and does not re-resolve; expiry/exclusion enforced at resolve time by `CapResolver.GetEffectiveCaps(now)` (line 69 filter `ExpiresAt is null || >= now`). Failing pin if exclusion broke: `Resolver_ExpiredContributorExcluded` (+ `Resolver_UnregisteredContributorExcluded`). Gate re-evaluated on every `CapApplyService.Apply` call (`Apply_GoesThroughGate`), so freshness is a resolve-time property.

**Q-81-05 ("accepted-path noted").** Phrase struck from all records. Resolver-as-source-of-truth restart-reconcile policy (spec silent beyond §2.8) logged as decision note **R-81-02 (NOTE, pending owner)** in the residual ledger — not owner-accepted, no self-acceptance.

**Q-81-06 (truncated hashes).** Primary byte-identity evidence = golden-map byte-equality pins (`TorrentGoldenOptionMapTests`, 4 pins) + 49/49 guard pins (factory `follow-torrent=mem` + exact hint). Full 64-hex current SHA256 posted, current-only, no baseline pair claimed: `TorrentSettings.cs`=`35EC14977A1E10320D7E46F2BF541FD88089C0F25E891FE3A71C6C8EF783F312`; `BitTorrentDownloader.cs`=`3030C9B2E2148C2B2E74289A3B1FD3878D7DE9D9398F83D31C1C82F97B471CAE`.

**Q-81-07 (per-DP tier reasons).** "SYNTHETIC" = contributor source, not evidence tier. 11 non-UI DP notes normalized to API / REAL-ENGINE (+ reason) appended in `deskpet/DP-81-xx/observed.md`. DP-81-13: API (sanitization pins + zero-hit byte scan). DP-81-14: UI, dual evidence (corrected forward-note screenshot + the redaction scan artifact sharing its filename prefix).

**Q-81-08 (counts/status).** (a) Status line now "PARTIAL (Qwen round-2 closure list) — posted to Qwen; owner acceptance pending. The agent does not self-accept." (RESULTS.md Status, Handshake, JSON). (b) Arithmetic: 60 §5 pins are INSIDE the Core assembly (`--list-tests`: exactly 60 `Task081*` methods in `Gannet.Core.Tests.dll` = 30 resolver + 30 integration; not a separate harness). 0.80 baseline 1781 + 60 pins = 1841; +1 non-C1 test added in the 0.81 window = 1842 executed/passed. (c) Classification filed under `qwen/round2-review.txt` + this bundle.

**Final gate (post-edits):** build 0 warnings / 0 errors; Core 1842/1842; Installer 4/4; 60 pins + 49 guard pins green; redaction byte scan 0 hits (24 files / 36307 bytes). Ledger: R-81-01 CLOSED, R-81-02 NOTE (pending owner), R-80-01 CLOSED-ENVIRONMENTAL, R-77-03 OPEN carried, R-73-01/R-76-04/05/06 FORWARD. Owner acceptance pending; 0.82 F19 gated.

Please classify; if clean, issue COMPLETE (reviewer classification) for owner acceptance.
