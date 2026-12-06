# R-79-03 — capability-probe flake — capture and classification

Captured 2026-11-19 per owner acceptance. Artifacts:
- `capability-probe-fail.trx` — TRX of the failing full-suite run (1 failed / 1734 passed).
- `capability-probe-fail.console.txt` — console output of the same run.

## Failing unit (exact)
`Gannet.Core.Tests.Aria2CapabilityProbeTests.ProbeOrLoadCached_RoundTripsAndInvalidatesOnBinaryChange`

```
System.IO.IOException : The process cannot access the file
'C:\Users\Akash\AppData\Local\Temp\gannet-probe-test-<guid>\aria2c-probe.exe'
because it is being used by another process.
   at System.IO.File.WriteAllBytes(...)
   at Gannet.Core.Tests.Aria2CapabilityProbeTests.ProbeOrLoadCached_RoundTripsAndInvalidatesOnBinaryChange()
      in ...\Aria2CapabilityProbeTests.cs:line 190
```

Line 190 is `File.WriteAllBytes(binary, bytes)` — the test corrupts the copied executable
immediately after `ProbeOrLoadCached` returned.

## Code path
`ProbeOrLoadCached` → `Probe` → two `RunHiddenProcess` calls (`--help=file-allocation`, `--version`).
`RunHiddenProcess` uses `Process.Start`, `WaitForExit(timeoutMs)`, drains stdout/stderr, and returns
the exit code. The probe therefore waits for the child to exit before returning.

## Repro evidence
A focused harness (`flakeprobe`, 20 iterations) repeated the exact sequence — copy binary →
`ProbeOrLoadCached` → immediate `File.WriteAllBytes` corruption — in isolation:
`iterations=20 io_failures=0 other_failures=0`.

So the probe releases the image reliably in isolation; the failure only appears under the full
parallel suite, where transient OS / antivirus file-lock windows are more likely.

## Classification
**Primary: (a) non-deterministic test (fix the test).** The fragile element is the test's
assumption that a just-executed executable is immediately writable. The probe satisfies its
contract (`WaitForExit` + drained pipes); the test performs a single un-retried
`File.WriteAllBytes`, which can hit a brief OS/AV lock.

**Contributing: (c) environment-dependent (document).** Windows image-lock teardown / Defender
scanning under parallel-suite load widens the lock window. This is why the focused repro is clean.

**(b) race in probe — considered and ruled out** by the 20/20 clean repro: the probe does not
deterministically return while holding the file.

## Recommended fix (owner: TASK 0.80 maintenance pass — NOT applied here)
Wrap the corruption write in the test with a bounded retry (e.g., 5 attempts, 50–200 ms backoff)
on `IOException`, or corrupt a separate copy rather than the executed file. Optionally add the
same bounded retry to `Save`'s cache write (best-effort already). Do not change the probe's
`WaitForExit` contract on the basis of this evidence.

## Residual status
R-79-03 stays **OPEN** with classification (a)+(c) recorded and a concrete fix path; the owner
assigned the fix to TASK 0.80. Closure requires the fix + a clean soak of repeated suite runs.
