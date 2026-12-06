# TASK 0.69 — Root-Cause Seams: Poll Premature Completion, Cross-Session Upload Bytes, No Stray .torrent Sidecars (2026-11-17)

Build 0 warnings / 0 errors; suite **1202/1202 Core.Tests + 4/4 Installer.Tests = 1206**. Live two-stage reproduction remains environment-blocked (see TASK 0.68 EVIDENCE); this task hardens the code seams Gemini identified from that failure and pins them deterministically.

## Seam 1 — Poll-loop premature completion
`DownloadManager.TryApplyTorrentSeedingFromPoll` now uses the pure `TorrentSeedingLifecycle.MustRemainSeeding(status, seeder, completed, total)`: when aria2 reports `completedLength >= totalLength` but status is still `active` with `seeder=true`, the row MUST stay in Seeding — never finalized on the size comparison. Only a genuine `complete` status (or a no-seed lifecycle) closes it. 3 unit pins.

## Seam 2 — Cross-session uploaded bytes
`DownloadRow` and `PersistedDownload` gained `PriorSessionUploadedBytes` (serialized into downloads.json, restored on startup). Pure helpers `RollUploadedIntoPrior(prior, current)` and `ComputeShareRatioAcrossSessions(prior, current, completed)` make the share-ratio numerator span sessions (aria2 resets `uploadedLength` to 0 on every fresh engine). 2 unit pins including the zero-completed-size guard.

## Seam 3 — No stray <sha1>.torrent beside the payload
Verified already correct: `BuildAria2JobOptions` sets `map["rpc-save-upload-metadata"] = "false"` so aria2 never writes an uploaded-metadata `.torrent` sidecar next to the payload; Gannet's own metadata cache and durable sibling descriptor remain the restore source. Pin added; all AT-01 golden TorrentOptionBuilder maps remain byte-identical (full suite green).

## Honest note
The live 30s seeding window from TASK 0.68 was never reproduced in this environment (server restarts killed the desktop session; a stuck 0% row with GID divergence occurred). These seams are code-verified and unit-pinned; live acceptance for the two-stage flow remains OPEN. Protected-orphan status changed by the environment restart (21064/28728 gone, 23384 reused by ShellHost.exe) — I did not stop any of them. Production downloads.json still 13 rows, untouched.
