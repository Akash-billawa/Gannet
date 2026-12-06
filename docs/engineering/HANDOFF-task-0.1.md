## REaDM — ENGINEERING HANDOFF

**Task ID:** TASK 0.1 — REPOSITORY, SPECIFICATION AND DESKPET RECONNAISSANCE

**Task title:** Reconnaissance, tracking infrastructure and evidence baseline

**Task status:** PARTIAL (all investigation/deliverable work done except ChatGPT review sign-off; no implementation work was in scope)

### 1. What I did
Reconnaissance only — no product code was changed in this task. Created the full engineering tracking set under `docs/engineering/`, verified the bundled engine against the authoritative spec, built a deterministic local BitTorrent swarm and captured real engine lifecycle evidence, protected the user's live store, and audited where the v1 work actually stands.

### 2. Files created/changed
Created: `docs/engineering/README.md`, `ROADMAP.md`, `REQUIREMENTS-TRACEABILITY.md`, `ARCHITECTURE-DECISIONS.md`, `SECURITY-REGISTER.md`, `TEST-RESULTS.md`, `DEFECT-REGISTER.md`, `RELEASE-CHECKLIST.md`. Replaced stale `docs/evidence/torrent-v1/requirements-traceability.md` with a pointer (superseded by the new register). No src changes. Live-store backup made to Temp (13 files, SHA-256 manifest) — live store itself untouched.

### 3. Key decisions
Shared application-owned aria2 engine (Option B) affirmed; WS notifications chosen over argv hooks; probe = bt-metadata-only; payload = separate select-file job; session restore anchored to infohash (`--input-file`, `--pause=true`, same GID); dist installer declared STALE; AT campaign not attempted in this task.

### 4. Tests performed
| Test | Result | Evidence |
|---|---|---|
| Build | PASS 0/0 | `dotnet build -c Release` |
| Unit tests | PASS 642/642 | `dotnet test` net8.0 |
| Bundled aria2 identity | PASS 1.37.0 / SHA-256 BE2099C2…FE9D70C2 | hash + `--version` |
| Real local swarm lifecycle | PASS | onDownloadStart→onBtDownloadComplete (payload complete, seeder=true)→~15.4 s seeding→onDownloadComplete; gid 7f233671d6186ee3; payload byte-identical (SHA-1) |
| Magnet metadata probe | PASS | 1,367 B `<infohash>.torrent` cached; 0 payload bytes; own trackers only |
| select-file=2 | PASS (+8,192 B boundary bleed, documented) | results/select-file-run-1.json |
| bt-remove-unselected-file | PASS safe | pre-existing user file preserved (aria2 err 13); placeholders deleted at completion w/ flag; selected preserved |
| Session restore | PASS (engine, unit) | `SessionRestore_RestoresPausedJobWithSameGid` |
| AT-01..AT-15 | NOT RUN | app acceptance campaign pending; DeskPet now available |
| Packaging/installer | NOT RUN (stale) | dist predates torrent work |

### 5. Bugs found
D-001 (P2) `rpc-save-upload-metadata=false` unset → stray `<sha1>.torrent` beside payloads (observed 2×); D-002 (P1) payload-complete marked Completed while still seeding; D-005 (P1) no durable completion outbox/reconnect; D-006 (P1) bt-remove-unselected app guard missing; D-007 (P2) no tellStatus reconciliation. Register updated.

### 6. Remaining issues
Everything required for v1 release: AT-01..AT-14 (and AT-15 for v1.1), engine-restart staged flow, watchdog 45/300 s, durable notification outbox, app-runtime lifecycle + full restart recovery, duplicate UI actions, tracker-tier verification on the binary, private-torrent app flows, packaging + clean-env gates, installer rebuild, evidence promotion from Temp. Live Gannet store (`%LOCALAPPDATA%\Gannet`) must be moved aside or quarantined before any test launch uses it (D-012).

### 7. Security assessment
No Critical/High open. Medium: S-002 (stray metadata leak → D-001), S-005 (private-torrent E2E unverified). Ten invariants mapped in SECURITY-REGISTER (loopback+secret VERIFIED at binary level; rest unit-level or NOT RUN). WS notification handshake is not itself authenticated in aria2 1.37.0 — documented, accepted, loopback-only (S-003).

### 8. Requirement traceability
v1 PARTIAL/TESTED at unit+binary level for engine path (OQ-01..07 resolved, OQ-10/11 tested, seeds/golden maps tested). AT-01..AT-14 NOT RUN. AT-11 BLOCKED (no restart flows). AT-04 BLOCKED (watchdog not implemented). AT-15 not started. v1.1/v2 not started. Packaging gate NOT GO.

### 9. Repository safety
HEAD b1aa8f5, master, 54 uncommitted entries, +5226/−2779 — nothing committed, nothing reverted, no other session's files touched, no DeskPet modification. User live store backed up; not yet moved.

### 10. Evidence
- `docs/engineering/README.md` (identity snapshot), `REQUIREMENTS-TRACEABILITY.md`, `TEST-RESULTS.md`, `DEFECT-REGISTER.md`, `SECURITY-REGISTER.md`, `RELEASE-CHECKLIST.md`
- `C:\Users\Akash\AppData\Local\Temp\opencode\torrent-testing\results\` : lifecycle-run-1.json, magnet-probe-run-1.json, select-file-run-1.json, bt-remove-unselected-run-1.json, bt-remove-unselected-clean.json
- `C:\Users\Akash\AppData\Local\Temp\opencode\gannet-live-backup-20261112-235451\` (protective backup; live store untouched)
- DeskPet 1.2.0 healthy (restarted this session; bridge connected); ChatGPT conversation located in Edge tab "One Job Session".

### 11. Recommended next step
ChatGPT should review this Task 0.1 report, then issue Task 0.2 as a single atomic instruction per the standing workflow.

**Request to ChatGPT:** Review this implementation report against the authoritative Gannet specification and previous roadmap. Verify whether the assigned task is genuinely complete. Identify missing requirements, regressions, security problems and test gaps. Then issue the next single, atomic OpenCode implementation instruction. Do not repeat completed work. Continue the project roadmap until the user explicitly says STOP.
