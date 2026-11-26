# DP-80-02 — add with explicit seed options (T8) / event distinction — observed

Real bundled aria2 1.37.0 + local tracker + local seeder, `lifecycle_test.py`.
Evidence: `build/P-80-02-lifecycle.json` (29,789 bytes).

- Payload verified: all four fixture files match source SHA1 (bytes 614400 / 204800 / 65536 / 41).
- Notifications in order:
  - `aria2.onDownloadStart`
  - `aria2.onBtDownloadComplete` (payload complete, seeding continues)
  - `aria2.onDownloadComplete` (~17 s later, seeding ends)
- `tellStatus` during the seeding window: `seeder=true`, `status=active`,
  `completedLength=884777`, `totalLength=884777`; final state `status=complete`.
- This confirms P-80-02's event distinction and seeder flag; F21 uses `onBtDownloadComplete`
  for Running→Seeding and state-based/seeder-false for Seeding→Complete.

T8 explicit option mapping is pinned deterministically by `SeedAddComposer_AlwaysWritesSeedRatio`
and `SeedAddComposer_AlwaysWritesSeedTime` (seed-ratio + seed-time always written, seed-time in
minutes). The real-engine getOption readback leg is carried to the DeskPet DP-80-02 live run.

Verdict: **PASS (event distinction + seeder flag, real engine); T8 mapping pinned**.
