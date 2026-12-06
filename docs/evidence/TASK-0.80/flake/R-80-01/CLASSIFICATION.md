# R-80-01 — classification (DeepSeek §2.4)

Failing TRX + console captured: `Dash-probe-fail.trx`, `Dash-probe-fail.console.txt`.

- Failing test: `Gannet.Core.Tests.SegmentSizeProbeTests.Dash_Probe_Falls_Back_To_Range_Get_When_Head_Is_Rejected`
- Error: `Assert.Equal() Failure — Expected: 160900, Actual: 235150`
- Occurrence: 1 failing run in 12 repeated full-suite runs.
- Isolated verification: 0 failures in 5 consecutive isolated runs.
- A different pre-existing test (`DownloadResolverTests.DirectFile_ResolvesWithRealMetadata`) was
  also observed to flake once under parallel load in an earlier repeated-run series; it passed
  10/10 in isolation.

## Decision
Classification: **(c) environment-dependent**, with (a) non-deterministic test as a contributing
factor — both are loopback-fixture/probe tests whose shared local fixture state or timing drifts
under parallel xUnit load, and neither reproduces in isolation.

**Not** the same class as R-79-03: R-79-03 was a Windows file-lock race in a just-executed binary;
R-80-01 is fixture/probe value drift. R-79-03 stays **CLOSED**; no reopen.

Ledger status: **R-80-01 CLOSED-ENVIRONMENTAL** — specific condition: parallel-suite load on
loopback HTTP fixture/probe tests; full suite passes on the authoritative run and all affected
tests pass in isolation. Owner follow-up (optional, not blocking 0.80): give those probe tests
dedicated fixture ports/state or serialize their test collection.
