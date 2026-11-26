# R-80-01 — observed (environmental condition named, per P-81-06)

Status: **CLOSED-ENVIRONMENTAL**.

Specific environmental condition: **parallel xUnit full-suite load on this machine causes loopback
HTTP fixture/probe tests to read a drifted fixture value or miss a timing window**. Captured failure:
`SegmentSizeProbeTests.Dash_Probe_Falls_Back_To_Range_Get_When_Head_Is_Rejected`,
`Assert.Equal` expected 160900 / actual 235150, in 1 of 12 repeated full-suite runs. A second
pre-existing test (`DownloadResolverTests.DirectFile_ResolvesWithRealMetadata`) flaked once in an
earlier series. Both passed 10/10 and 0/5 respectively in isolation.

Why C1 is unaffected: C1's tests are deterministic unit tests (fake clock, in-memory providers) plus
the loopback seeder fixture used in 0.76–0.80; they do not depend on the head/range probe timing or
the resolver's fixture-server state. P-81-06 check: proceed — flake condition is probe-specific, not a
nondeterminism in C1's suite.
