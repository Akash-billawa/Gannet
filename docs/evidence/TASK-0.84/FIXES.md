# TASK 0.84 — defects found and fixed during implementation

## FIX-84-01 — C1 concurrent-cap binding attribution was empty (production bug, 0.81 lineage)

**Found by:** DP-10 / DP-14 real-engine proofs. **Severity:** medium (observability/correctness of attribution, not value).

**Symptom.** `CapResolver.GetEffectiveCaps(now).MaxConcurrentDownloads.BindingSource` was always `""`,
even when the resolved `-j` value came from a contributor. This made DP-10 (`binding == "watchdog.f25"`)
and DP-14 (`binding == "user-explicit"`) fail their binding assertion despite correct values/read-backs.

**Root cause.** `src/Gannet.Core/Caps/CapResolver.cs` `ResolveRate` (rate caps) constructs
`new EffectiveCapValue(final, binding, bindingSource)` (3 args), but `ResolveConcurrent` (`-j`) constructed
`new EffectiveCapValue(final, binding)` (2 args), leaving the optional singular `BindingSource` at its
default `""`. The plural `BindingSources` was populated in both; the singular attribution field — the one
asserted by the 0.81 resolver pin `Task081ResolverTests` for upload — was silently omitted for `-j`.
Latent since 0.81; only surfaced when F25 needed `-j` attribution.

**Fix.** `ResolveConcurrent` now computes `bindingSource = binding.Length == 0 ? "" : binding[0]` and
passes it as the third constructor argument, exactly mirroring `ResolveRate`. No §5 pin, requirement, or
freeze change; this is a defect repair, not a deviation. §5 IDs remain frozen at 64.

**Verification.** 0.81 resolver pins 60/60 pass; full Core suite 2075/2075; Installer 4/4; Release 0/0.
After the fix, real-engine DP-10 and DP-14 pass with `binding=watchdog.f25` / `binding=user-explicit`.

**Owner visibility.** Recorded here for the acceptance pass; no self-acceptance implied.

---

## FIX-84-02 — shipped watchdog consumed NOMINAL connections, not observed (production wiring gap)

**Found by:** DP-09 shipped-app proof design review. **Severity:** medium (violates R-84
"pressure uses observed aggregateConnections, never the nominal sum" in the shipped app).

**Symptom.** `DownloadRow.Connections` is set once at row creation from
`settings.ResolveConnectionsForUrl(...)` — the *configured* value — and was never updated from aria2.
`WatchdogHost.OnRefreshTick` summed that nominal value, so shipped-app pressure would have been driven by
configuration rather than measured connections. Core evaluator/pins were already correct; the gap was
isolated to the Shell host feeding the snapshot.

**Fix (Shell, production wiring):**
1. `DownloadModels.cs`: added `DownloadRow.ObservedConnections` (`long?`) and `NoteObservedConnections(long?)`.
2. `DownloadManager.cs`: the existing torrent `TellStatusAsync` poll now parses `statusNode["connections"]`
   and calls `NoteObservedConnections` — no new RPC, no new timer.
3. `MainWindow.xaml.cs`: the refresh-tick hook feeds only rows with non-null observed values.
4. `WatchdogHost.cs`: `OnRefreshTick(IReadOnlyList<long>)` maps an empty observation set to
   `aggregateConnections: null` ⇒ Unknown ⇒ no pressure (never a fabricated zero).

**Verification.** Release build 0/0; full Core suite 2075/2075 + Installer 4/4 unchanged (Core fix only).
Shipped-app DP-09 real-torrent proof being re-run against this fix.

**Owner visibility.** Recorded for acceptance; no self-acceptance implied.
