# DP-84-09 — SHIPPED-APP composition-root proof (REAL torrent)

- **tier**: SHIPPED-APP (REAL-ENGINE evidence)
- **tier_qualifier**: shipped composition root
- **scope_note**: Web-seed-only real .torrent; observed connections=1 from the shipped engine's own TellStatus poll; budget seeded to 1; all numbers measured at runtime.
- **production driver**: DownloadManager.EnginePollHook from real TellStatus poll (background thread, off UI thread); no UI DispatcherTimer drives the watchdog.
- **timestamp (UTC)**: 2026-11-22T00:57:47.9400327+00:00
- **artifact**: docs/evidence/TASK-0.84/integration/Q84-engine-proofs.json
- **verdict**: PASS

## Reason (honest)
SHIPPED-app proof complete: real torrent produced 1 connections on the shipped engine; all three journal/RPC evidence classes (a) caps.computed binding, (b) caps.applied cause=resolver, (c) engine read-back=2 were captured from the SHIPPED app's own journal/engine. Disclosed: watchdog config (budget/dwell) is pre-seeded test setup; connections and engine state are real.

## measured
- `shipped_executable`: C:\REA\Gannet\src\Gannet.Shell\bin\Release\net8.0-windows\Gannet.Shell.exe
- `launched`: True
- `process_id`: 44812
- `cli`: --test-mode --test-profile <disposable> --smoke-url http://127.0.0.1:<port>/payload.torrent --smoke-dir <profile>/downloads --smoke-info
- `disposable_profile`: C:\Users\Akash\AppData\Local\Temp\Gannet-TestRuns\c43cc4977dba4dc396e17f62d372680c
- `torrent_sha256`: 230B5BB4228FD6B33883DA1558495B422F98EFCA51FEFFA9C149C7DCBBA2D8BF
- `torrent_web_seed`: http://127.0.0.1:39645/payload.bin
- `torrent_tracker`: http://127.0.0.1:39645/announce
- `seeded_watchdog_config`: [ConnectionBudget, 1] | [MasterEnabled, True] | [EngageDwellMs, 1000] | [BrakeMaxConcurrent, 2]
- `torrent_probe`: own-engine torrent probe: gid=6bc9493b304cabc5 status=active connections=1 webseed=http://127.0.0.1:39645/payload.bin tracker=http://127.0.0.1:39645/announce
- `shipped_engine_rpc`: [port, 32870] | [pid, 47332] | [rpc_error, ] | [discovery, Win32_Process.CommandLine of the shipped app's aria2c child, anchored on the disposable profile path (--rpc-listen-port / --rpc-secret)]
- `shipped_torrent_gid`: c946d8bfb8af4a97
- `shipped_torrent_status`: active
- `real_observed_connections_shipped_engine`: 1
- `connection_source`: SHIPPED app's own aria2c via JSON-RPC aria2.tellActive (NOT harness-composed)
- `rpc_samples`: 2026-11-22T00:56:58.4400297+00:00 connections=1 status=active gid=c946d8bfb8af4a97 max-concurrent-downloads=5 | 2026-11-22T00:56:58.9506051+00:00 connections=1 status=active gid=c946d8bfb8af4a97 max-concurrent-downloads=5 | 2026-11-22T00:56:59.4594881+00:00 connections=1 status=active gid=c946d8bfb8af4a97 max-concurrent-downloads=5 | 2026-11-22T00:56:59.9668685+00:00 connections=1 status=active gid=c946d8bfb8af4a97 max-concurrent-downloads=5 | 2026-11-22T00:57:00.4794652+00:00 connections=1 status=active gid=c946d8bfb8af4a97 max-concurrent-downloads=5 | 2026-11-22T00:57:00.9960304+00:00 connections=1 status=active gid=c946d8bfb8af4a97 max-concurrent-downloads=5 | 2026-11-22T00:57:01.5026542+00:00 connections=1 status=active gid=c946d8bfb8af4a97 max-concurrent-downloads=5 | 2026-11-22T00:57:02.0160219+00:00 connections=1 status=active gid=c946d8bfb8af4a97 max-concurrent-downloads=5 | 2026-11-22T00:57:02.5332164+00:00 connections=1 status=active gid=c946d8bfb8af4a97 max-concurrent-downloads=5 | 2026-11-22T00:57:03.0465645+00:00 connections=1 status=active gid=c946d8bfb8af4a97 max-concurrent-downloads=5 | 2026-11-22T00:57:03.5547245+00:00 connections=1 status=active gid=c946d8bfb8af4a97 max-concurrent-downloads=5 | 2026-11-22T00:57:04.0617559+00:00 connections=1 status=active gid=c946d8bfb8af4a97 max-concurrent-downloads=5 | 2026-11-22T00:57:04.5935251+00:00 connections=1 status=active gid=c946d8bfb8af4a97 max-concurrent-downloads=5 | 2026-11-22T00:57:05.1009424+00:00 connections=1 status=active gid=c946d8bfb8af4a97 max-concurrent-downloads=5 | 2026-11-22T00:57:05.6200546+00:00 connections=1 status=active gid=c946d8bfb8af4a97 max-concurrent-downloads=5 | 2026-11-22T00:57:06.1289593+00:00 connections=1 status=active gid=c946d8bfb8af4a97 max-concurrent-downloads=5 | 2026-11-22T00:57:06.6349801+00:00 connections=1 status=active gid=c946d8bfb8af4a97 max-concurrent-downloads=2 | 2026-11-22T00:57:07.1427808+00:00 connections=1 status=active gid=c946d8bfb8af4a97 max-concurrent-downloads=2 | 2026-11-22T00:57:07.6531058+00:00 connections=1 status=active gid=c946d8bfb8af4a97 max-concurrent-downloads=2 | 2026-11-22T00:57:08.1595144+00:00 connections=1 status=active gid=c946d8bfb8af4a97 max-concurrent-downloads=2
- `caps.contributor_registered(watchdog.f25/SOFT)`: 2026-11-22T00:56:55.1963406+00:00 source_id=watchdog.f25 priority=SOFT
- `(a) caps.computed binding=watchdog.f25`: 2026-11-22T00:57:00.6420874+00:00 concurrent=2 binding_concurrent=["watchdog.f25"] binding_sources=["watchdog.f25"]
- `(b) caps.applied(max-concurrent-downloads)`: 2026-11-22T00:57:06.2063884+00:00 option=max-concurrent-downloads new=2 cause=resolver
- `(c) settings.global_applied read-back`: 2026-11-22T00:57:06.1909594+00:00 option=max-concurrent-downloads intended=2 read_back=2 status=applied cause=resolver
- `watchdog.* events`: 
- `stderr_tail`: (null)

## readback
- `max-concurrent-downloads_before`: 5
- `max-concurrent-downloads_after_rpc`: 2
- `brake_value_from_caps.applied`: 2
- `read_back_value_from_settings.global_applied`: 2
- `direct_rpc_sample_at_brake`: 2026-11-22T00:57:43.5372768+00:00 connections=1 status=active gid=c946d8bfb8af4a97 max-concurrent-downloads=2
- `proof_c`: 2026-11-22T00:57:06.1909594+00:00 option=max-concurrent-downloads intended=2 read_back=2 status=applied cause=resolver
- `source`: SHIPPED app engine JSON-RPC aria2.getGlobalOption AND its own settings.global_applied journal read_back

