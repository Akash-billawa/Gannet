# R-80-02 (FIXED) — latent time-dependent 0.79 pin

Observed during 0.80 P-80-01 regression: `Task079PinTests.BuiltinUpdate_PreservesUserModified`
began failing 12/12 in isolation once wall-clock passed **12:00 UTC**.

Root cause: the pin used a fixed `Now = 2026-11-19T12:00:00Z`, but `ProfileStore` seeds built-ins
with `DateTimeOffset.UtcNow` and enforces optimistic concurrency (`stored updated_at > p.UpdatedAt`
rejects the write). Once real UTC time passed 12:00, the built-in's seed timestamp was newer than
the test's fixed `Now`, so the update was rejected and the assertion hit a `KeyNotFoundException`.

Classification: **(a) non-deterministic/time-dependent test** (not production). Fix: use
`DateTimeOffset.UtcNow` at the call site in all three `BuiltinUpdate_*` pins. Applied in
`src/Gannet.Core.Tests/Settings/Profiles/Task079PinTests.cs`; the three pins now pass 3/3.

No production change. No new residual — recorded as maintenance under 0.80 P-80-01.
