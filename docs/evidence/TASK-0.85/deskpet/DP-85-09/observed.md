# DP-85-09 — SHIPPED-APP composition-root proof (REAL torrent)

- **tier**: REAL-ENGINE
- **tier_qualifier**: shipped composition root (SHIPPED Release app)
- **composition**: shipped
- **timestamp (UTC)**: 2026-11-22T04:04:15.4100208+00:00
- **artifact**: docs/evidence/TASK-0.85/integration/Q85-engine-proofs.json
- **verdict**: PASS

## Reason (honest)
SHIPPED-app proof complete: real torrent produced 1 connections on the shipped engine with real low-quality narrow keys (numSeeders=0, uploadSpeed=0, downloadSpeed=110138); caps.computed bound balance.f4, caps.applied cause=resolver = 2, settings.global_applied read_back=2, engine -j 5->2, no per-torrent write. Disclosed: only balance.json CONFIG was seeded.

## measured
- `shipped_executable`: C:\REA\Gannet\src\Gannet.Shell\bin\Release\net8.0-windows\Gannet.Shell.exe
- `launched`: True
- `process_id`: 7896
- `cli`: --test-mode --test-profile <disposable> --smoke-url http://127.0.0.1:<port>/payload.torrent --smoke-dir <profile>/downloads --smoke-info
- `disposable_profile`: C:\Users\Akash\AppData\Local\Temp\Gannet-TestRuns\ad8fd7b7b0aa4519b22733cddfc9fea6
- `torrent_sha256`: 5B72F55FBF04AE074612499E09A58323700CE036B7F011CA6561F4B28EDD3F6C
- `torrent_web_seed`: http://127.0.0.1:39819/payload.bin
- `torrent_tracker`: http://127.0.0.1:39819/announce
- `seeded_balance_config`: [MasterEnabled, True], [PoorSeedRatio, 0.5], [GoodSeedRatio, 0.9], [EngageDwellMs, 1000], [CautiousMaxConcurrent, 2]
- `torrent_probe`: own-engine torrent probe: gid=2638765b8d272431 status=active connections=1 numSeeders=0 uploadSpeed=0 downloadSpeed=138847 webseed=http://127.0.0.1:39819/payload.bin tracker=http://127.0.0.1:39819/announce
- `shipped_engine_rpc`: [port, 51461], [pid, 26184], [rpc_error, ], [discovery, Win32_Process.CommandLine of the shipped app's aria2c child, anchored on the disposable profile run id]
- `shipped_torrent_gid`: 27c5e115f8d02301
- `shipped_torrent_status`: active
- `real_observed_connections_shipped_engine`: 1
- `real_narrow_keys_shipped_engine`: [numSeeders, 0], [connections, 1], [uploadSpeed, 0], [downloadSpeed, 110138], [activeTorrents, 1]
- `connection_source`: SHIPPED app's OWN aria2c via JSON-RPC aria2.tellActive (NOT harness-composed)
- `rpc_samples`: 2026-11-22T04:03:31.7654322+00:00 connections=1 numSeeders=0 uploadSpeed=0 downloadSpeed=115177 status=active gid=27c5e115f8d02301 max-concurrent-downloads=5, 2026-11-22T04:03:32.2688432+00:00 connections=1 numSeeders=0 uploadSpeed=0 downloadSpeed=122154 status=active gid=27c5e115f8d02301 max-concurrent-downloads=5, 2026-11-22T04:03:32.7728063+00:00 connections=1 numSeeders=0 uploadSpeed=0 downloadSpeed=114355 status=active gid=27c5e115f8d02301 max-concurrent-downloads=5, 2026-11-22T04:03:33.2770681+00:00 connections=1 numSeeders=0 uploadSpeed=0 downloadSpeed=110223 status=active gid=27c5e115f8d02301 max-concurrent-downloads=5, 2026-11-22T04:03:33.7798916+00:00 connections=1 numSeeders=0 uploadSpeed=0 downloadSpeed=114174 status=active gid=27c5e115f8d02301 max-concurrent-downloads=5, 2026-11-22T04:03:34.2849960+00:00 connections=1 numSeeders=0 uploadSpeed=0 downloadSpeed=111383 status=active gid=27c5e115f8d02301 max-concurrent-downloads=5, 2026-11-22T04:03:34.7917934+00:00 connections=1 numSeeders=0 uploadSpeed=0 downloadSpeed=109378 status=active gid=27c5e115f8d02301 max-concurrent-downloads=5, 2026-11-22T04:03:35.2943124+00:00 connections=1 numSeeders=0 uploadSpeed=0 downloadSpeed=111918 status=active gid=27c5e115f8d02301 max-concurrent-downloads=5, 2026-11-22T04:03:35.7982629+00:00 connections=1 numSeeders=0 uploadSpeed=0 downloadSpeed=110365 status=active gid=27c5e115f8d02301 max-concurrent-downloads=5, 2026-11-22T04:03:36.3030954+00:00 connections=1 numSeeders=0 uploadSpeed=0 downloadSpeed=109076 status=active gid=27c5e115f8d02301 max-concurrent-downloads=5, 2026-11-22T04:03:36.8098498+00:00 connections=1 numSeeders=0 uploadSpeed=0 downloadSpeed=110919 status=active gid=27c5e115f8d02301 max-concurrent-downloads=5, 2026-11-22T04:03:37.3148151+00:00 connections=1 numSeeders=0 uploadSpeed=0 downloadSpeed=109797 status=active gid=27c5e115f8d02301 max-concurrent-downloads=5, 2026-11-22T04:03:37.8267287+00:00 connections=1 numSeeders=0 uploadSpeed=0 downloadSpeed=108798 status=active gid=27c5e115f8d02301 max-concurrent-downloads=5, 2026-11-22T04:03:38.3302738+00:00 connections=1 numSeeders=0 uploadSpeed=0 downloadSpeed=110237 status=active gid=27c5e115f8d02301 max-concurrent-downloads=2, 2026-11-22T04:03:38.8344703+00:00 connections=1 numSeeders=0 uploadSpeed=0 downloadSpeed=109412 status=active gid=27c5e115f8d02301 max-concurrent-downloads=2, 2026-11-22T04:03:39.3408472+00:00 connections=1 numSeeders=0 uploadSpeed=0 downloadSpeed=108636 status=active gid=27c5e115f8d02301 max-concurrent-downloads=2, 2026-11-22T04:03:39.8489285+00:00 connections=1 numSeeders=0 uploadSpeed=0 downloadSpeed=109845 status=active gid=27c5e115f8d02301 max-concurrent-downloads=2, 2026-11-22T04:03:40.3529313+00:00 connections=1 numSeeders=0 uploadSpeed=0 downloadSpeed=109155 status=active gid=27c5e115f8d02301 max-concurrent-downloads=2, 2026-11-22T04:03:40.8595318+00:00 connections=1 numSeeders=0 uploadSpeed=0 downloadSpeed=110210 status=active gid=27c5e115f8d02301 max-concurrent-downloads=2, 2026-11-22T04:03:41.3643580+00:00 connections=1 numSeeders=0 uploadSpeed=0 downloadSpeed=109682 status=active gid=27c5e115f8d02301 max-concurrent-downloads=2
- `shipped_rpc_methods_issued`: aria2.getGlobalOption, aria2.tellActive, aria2.getOption
- `shipped_getPeers_calls`: 0
- `caps.contributor_registered(balance.f4/SOFT)`: 2026-11-22T04:03:29.9836615+00:00 source_id=balance.f4 priority=SOFT
- `(a) caps.computed binding=balance.f4`: 2026-11-22T04:03:32.6435757+00:00 concurrent=2 binding_concurrent=["balance.f4"], 2026-11-22T04:04:12.5984642+00:00 concurrent=2 binding_concurrent=["user-explicit"]
- `(b) caps.applied(max-concurrent-downloads)`: 2026-11-22T04:03:37.9853174+00:00 option=max-concurrent-downloads new=2 cause=resolver
- `(c) settings.global_applied read-back`: 2026-11-22T04:03:37.9810145+00:00 option=max-concurrent-downloads intended=2 read_back=2 status=applied cause=resolver
- `balance.* journal events`: 
- `per_torrent_option_write_events`: 
- `per_torrent_options_unchanged`: True
- `per_torrent_bt-max-peers`: 55 -> 55
- `per_torrent_bt-request-peer-speed-limit`: 51200 -> 51200

## readback
- `max-concurrent-downloads_before`: 5
- `max-concurrent-downloads_after_rpc`: 2
- `brake_value_from_caps.applied`: 2
- `read_back_value_from_settings.global_applied`: 2
- `direct_rpc_sample_at_brake`: 2026-11-22T04:04:11.6582625+00:00 connections=1 numSeeders=0 uploadSpeed=0 downloadSpeed=110138 status=active gid=27c5e115f8d02301 max-concurrent-downloads=2
- `proof_c`: 2026-11-22T04:03:37.9810145+00:00 option=max-concurrent-downloads intended=2 read_back=2 status=applied cause=resolver
- `harness_baseline_j_not_composed`: 16
- `source`: SHIPPED app engine JSON-RPC aria2.getGlobalOption AND its own settings.global_applied journal read_back

