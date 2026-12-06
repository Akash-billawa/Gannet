# DP-89-09 — REAL-ENGINE observed

- **tier**: REAL-ENGINE
- **tier_qualifier**: SHIPPED composition root (SHIPPED app + its OWN real aria2c; TEST-MODE-ONLY trigger; INJECTED adapter event where noted; no harness-composed feature logic)
- **composition**: shipped
- **timestamp (UTC)**: 2026-11-22T09:09:17.1087894+00:00
- **engine**: bundled aria2c aria2 version 1.37.0
- **artifact**: docs/evidence/TASK-0.89/integration/Q89-engine-proofs.json
- **verdict**: PASS

## Claim
DP-09: adapter restore => resume all torrents. A controlled test-mode AdapterObservation (INJECTED_SOURCE) evaluates Bound; Gate-routed ResumeAll resumes the genuinely paused real rows; journal vpn.adapter_restored + vpn.torrents_resumed; payload preserved.

## measured
- `scenario`: restore
- `shipped_executable`: C:\REA\Gannet\src\Gannet.Shell\bin\Release\net8.0-windows\Gannet.Shell.exe
- `launched`: True
- `app_process_id`: 41700
- `cli`: --test-mode --test-profile <disposable> --smoke-url http://127.0.0.1:40823/payload.torrent --smoke-dir <disposable> --smoke-vpn-report <disposable> --smoke-vpn-scenario restore
- `disposable_profile`: C:\Users\Akash\AppData\Local\Temp\Gannet-TestRuns\e5e0521b33564b91b58a15d672e6fb70
- `journal_path`: C:\Users\Akash\AppData\Local\Temp\Gannet-TestRuns\e5e0521b33564b91b58a15d672e6fb70\journal\observer-journal.db
- `torrent_sha256`: 495A65DB7C512FF31A68FF22116BBCA67A4127E00BEC054E115B0701C1697547
- `torrent_web_seed`: http://127.0.0.1:40823/payload.bin
- `torrent_tracker`: http://127.0.0.1:40823/announce
- `shipped_engine_rpc`: [{"Key":"port","Value":55372},{"Key":"pid","Value":37112},{"Key":"version","Value":"aria2 version 1.37.0"},{"Key":"discovery","Value":"Win32_Process.CommandLine of the shipped app\u0027s aria2c child, anchored on the disposable profile run id"}]
- `new_engine_rpc`: (null)
- `hook_report`: [{"Key":"HOOK","Value":"VpnSmoke/AutoSmokeVpn"},{"Key":"SCENARIO_ARG","Value":"restore"},{"Key":"WAIT_TICKS","Value":"8"},{"Key":"STATE_INITIAL","Value":"Running"},{"Key":"GID_INITIAL","Value":"3b661ae690ffd923"},{"Key":"FILESIZE","Value":"8388608"},{"Key":"ENGINE_PID_BEFORE","Value":"37112"},{"Key":"PAYLOAD_EXISTS_BEFORE","Value":"True"},{"Key":"PAYLOAD_BYTES_BEFORE","Value":"8388608"},{"Key":"INJECTED_SOURCE","Value":"test-mode AdapterObservation (NOT a real NIC down/up); Gate/engine/journal/row states are real"},{"Key":"ROW_STATES_PRE_RESUME","Value":"3b661ae690ffd923:Paused"},{"Key":"EVAL_ADAPTER_ID","Value":"11111111-2222-3333-4444-555555555555"},{"Key":"EVAL_STATE","Value":"Bound"},{"Key":"EVAL_CAN_DETERMINE","Value":"True"},{"Key":"EVAL_REASON","Value":"adapter-up-and-bound"},{"Key":"EVAL_MAY_ACT","Value":"True"},{"Key":"EVAL_FAILSAFE","Value":"Bound"},{"Key":"MAY_RESUME","Value":"True"},{"Key":"R1_ACTION","Value":"ResumeAll"},{"Key":"R1_APPLIED","Value":"True"},{"Key":"R1_GATE_REASON","Value":"allowed"},{"Key":"R1_RESTART_REQUIRED","Value":"False"},{"Key":"ACTION_REQUEST_COUNT","Value":"1"},{"Key":"APPLIED_COUNT","Value":"1"},{"Key":"BLOCKED_COUNT","Value":"0"},{"Key":"ROW_STATES_AFTER","Value":"2f589c9b9e6b7f84:Running"},{"Key":"GID_FINAL","Value":"2f589c9b9e6b7f84"},{"Key":"STATE_FINAL","Value":"Running"},{"Key":"PAYLOAD_EXISTS","Value":"True"},{"Key":"PAYLOAD_PATH","Value":"C:\\Users\\Akash\\AppData\\Local\\Temp\\Gannet-TestRuns\\e5e0521b33564b91b58a15d672e6fb70\\downloads\\Torrents\\payload.bin"},{"Key":"PAYLOAD_BYTES","Value":"8388608"},{"Key":"ENGINE_PID_FINAL","Value":"37112"},{"Key":"BOUND_CLAIM","Value":"none (Unknown is never rendered bound)"},{"Key":"DONE","Value":"1"}]
- `active_gids`: ["2f589c9b9e6b7f84"]
- `global_option_before`: [{"Key":"allow-overwrite","Value":"false"},{"Key":"allow-piece-length-change","Value":"false"},{"Key":"always-resume","Value":"true"},{"Key":"async-dns","Value":"true"},{"Key":"auto-file-renaming","Value":"true"},{"Key":"auto-save-interval","Value":"60"},{"Key":"bt-detach-seed-only","Value":"true"},{"Key":"bt-enable-hook-after-hash-check","Value":"true"},{"Key":"bt-enable-lpd","Value":"false"},{"Key":"bt-force-encryption","Value":"false"},{"Key":"bt-hash-check-seed","Value":"true"},{"Key":"bt-load-saved-metadata","Value":"false"},{"Key":"bt-max-open-files","Value":"100"},{"Key":"bt-max-peers","Value":"55"},{"Key":"bt-metadata-only","Value":"false"},{"Key":"bt-min-crypto-level","Value":"plain"},{"Key":"bt-remove-unselected-file","Value":"false"},{"Key":"bt-request-peer-speed-limit","Value":"51200"},{"Key":"bt-require-crypto","Value":"false"},{"Key":"bt-save-metadata","Value":"false"},{"Key":"bt-seed-unverified","Value":"false"},{"Key":"bt-stop-timeout","Value":"0"},{"Key":"bt-tracker-connect-timeout","Value":"60"},{"Key":"bt-tracker-interval","Value":"0"},{"Key":"bt-tracker-timeout","Value":"60"},{"Key":"check-certificate","Value":"true"},{"Key":"check-integrity","Value":"false"},{"Key":"conditional-get","Value":"false"},{"Key":"conf-path","Value":"C:/Users/Akash/.config/aria2/aria2.conf"},{"Key":"connect-timeout","Value":"60"},{"Key":"console-log-level","Value":"notice"},{"Key":"content-disposition-default-utf8","Value":"false"},{"Key":"continue","Value":"false"},{"Key":"daemon","Value":"false"},{"Key":"deferred-input","Value":"false"},{"Key":"dht-file-path","Value":"C:\\Users\\Akash\\AppData\\Local\\Temp\\Gannet-TestRuns\\e5e0521b33564b91b58a15d672e6fb70\\dht.dat"},{"Key":"dht-file-path6","Value":"C:\\Users\\Akash\\AppData\\Local\\Temp\\Gannet-TestRuns\\e5e0521b33564b91b58a15d672e6fb70\\dht6.dat"},{"Key":"dht-listen-port","Value":"6881-6999"},{"Key":"dht-message-timeout","Value":"10"},{"Key":"dir","Value":"C:\\REA\\Gannet\\src\\Gannet.Shell\\bin\\Release\\net8.0-windows"},{"Key":"disable-ipv6","Value":"false"},{"Key":"disk-cache","Value":"16777216"},{"Key":"download-result","Value":"default"},{"Key":"dry-run","Value":"false"},{"Key":"dscp","Value":"0"},{"Key":"enable-color","Value":"true"},{"Key":"enable-dht","Value":"true"},{"Key":"enable-dht6","Value":"false"},{"Key":"enable-http-keep-alive","Value":"true"},{"Key":"enable-http-pipelining","Value":"false"},{"Key":"enable-mmap","Value":"false"},{"Key":"enable-peer-exchange","Value":"true"},{"Key":"enable-rpc","Value":"true"},{"Key":"event-poll","Value":"select"},{"Key":"file-allocation","Value":"prealloc"},{"Key":"follow-metalink","Value":"true"},{"Key":"follow-torrent","Value":"true"},{"Key":"force-save","Value":"false"},{"Key":"ftp-pasv","Value":"true"},{"Key":"ftp-reuse-connection","Value":"true"},{"Key":"ftp-type","Value":"binary"},{"Key":"hash-check-only","Value":"false"},{"Key":"help","Value":"#basic"},{"Key":"http-accept-gzip","Value":"false"},{"Key":"http-auth-challenge","Value":"false"},{"Key":"http-no-cache","Value":"false"},{"Key":"human-readable","Value":"true"},{"Key":"keep-unfinished-download-result","Value":"true"},{"Key":"listen-port","Value":"6881-6999"},{"Key":"log-level","Value":"debug"},{"Key":"lowest-speed-limit","Value":"0"},{"Key":"max-concurrent-downloads","Value":"5"},{"Key":"max-connection-per-server","Value":"1"},{"Key":"max-download-limit","Value":"0"},{"Key":"max-download-result","Value":"1000"},{"Key":"max-file-not-found","Value":"0"},{"Key":"max-mmap-limit","Value":"9223372036854775807"},{"Key":"max-overall-download-limit","Value":"0"},{"Key":"max-overall-upload-limit","Value":"0"},{"Key":"max-resume-failure-tries","Value":"0"},{"Key":"max-tries","Value":"5"},{"Key":"max-upload-limit","Value":"0"},{"Key":"metalink-enable-unique-protocol","Value":"true"},{"Key":"metalink-preferred-protocol","Value":"none"},{"Key":"min-split-size","Value":"20971520"},{"Key":"min-tls-version","Value":"TLSv1.2"},{"Key":"netrc-path","Value":"C:/Users/Akash/.netrc"},{"Key":"no-conf","Value":"false"},{"Key":"no-file-allocation-limit","Value":"5242880"},{"Key":"no-netrc","Value":"false"},{"Key":"no-proxy","Value":"127.0.0.1,localhost,::1"},{"Key":"no-want-digest-header","Value":"false"},{"Key":"optimize-concurrent-downloads","Value":"false"},{"Key":"parameterized-uri","Value":"false"},{"Key":"pause-metadata","Value":"false"},{"Key":"peer-agent","Value":"aria2/1.37.0"},{"Key":"peer-id-prefix","Value":"A2-1-37-0-"},{"Key":"piece-length","Value":"1048576"},{"Key":"proxy-method","Value":"get"},{"Key":"quiet","Value":"true"},{"Key":"realtime-chunk-checksum","Value":"true"},{"Key":"remote-time","Value":"false"},{"Key":"remove-control-file","Value":"false"},{"Key":"retry-wait","Value":"0"},{"Key":"reuse-uri","Value":"true"},{"Key":"rpc-allow-origin-all","Value":"false"},{"Key":"rpc-listen-all","Value":"false"},{"Key":"rpc-listen-port","Value":"55372"},{"Key":"rpc-max-request-size","Value":"2097152"},{"Key":"rpc-save-upload-metadata","Value":"true"},{"Key":"rpc-secure","Value":"false"},{"Key":"save-not-found","Value":"true"},{"Key":"save-session","Value":"C:/Users/Akash/AppData/Local/Temp/Gannet-TestRuns/e5e0521b33564b91b58a15d672e6fb70/sessions/torrent-engine.session"},{"Key":"save-session-interval","Value":"30"},{"Key":"seed-ratio","Value":"1.0"},{"Key":"server-stat-timeout","Value":"86400"},{"Key":"show-console-readout","Value":"true"},{"Key":"show-files","Value":"false"},{"Key":"socket-recv-buffer-size","Value":"0"},{"Key":"split","Value":"5"},{"Key":"stderr","Value":"false"},{"Key":"stop","Value":"0"},{"Key":"stream-piece-selector","Value":"default"},{"Key":"summary-interval","Value":"60"},{"Key":"timeout","Value":"60"},{"Key":"truncate-console-readout","Value":"true"},{"Key":"uri-selector","Value":"feedback"},{"Key":"use-head","Value":"false"},{"Key":"user-agent","Value":"aria2/1.37.0"}]
- `global_option_after`: []
- `rpc_after_stop`: (null)
- `readback_error`: (null)
- `journal_all_kinds`: ["resolver.capability","caps.contributor_registered","torrent.added","observer.state.changed","caps.debounce_hold","vpn.config_changed","health.factor_unknown","swarm.stall_detected","vpn.adapter_state_changed","vpn.restart_pending","vpn.torrents_resumed","vpn.adapter_restored","health.score_changed"]
- `journal_count`: 24
- `scenario_error`: (null)
- `injected_source`: test-mode AdapterObservation (NOT a real NIC down/up); Gate/engine/journal/row states are real
- `eval_state`: Bound
- `eval_can_determine`: True
- `eval_reason`: adapter-up-and-bound
- `gate_reason`: allowed
- `action`: ResumeAll
- `row_states_pre_resume`: 3b661ae690ffd923:Paused
- `row_states_after`: 2f589c9b9e6b7f84:Running
- `paused_delta`: -1
- `journal_vpn_kinds`: ["vpn.config_changed","vpn.adapter_state_changed","vpn.restart_pending","vpn.torrents_resumed","vpn.adapter_restored"]
- `shipped_audit_vpn_lines`: ["2026-11-22T09:08:40.2215398Z pid=41700 vpn-guard: ResumeAll rows=1"]
- `payload_bytes_before`: 8388608
- `payload_bytes_after`: 8388608

## readback
- `source`: injected adapter observation + real Gate decision + real row states + shipped journal
- `composition`: shipped

## Reason (honest)
Injected adapter-up+bound observation evaluated Bound, Gate reason=allowed, ResumeAll applied (paused delta < 0), vpn.adapter_restored + vpn.torrents_resumed journaled, payload preserved. No real NIC was enabled.

## DeskPet / trigger disclosure
No DeskPet UI gesture was used. The guard was triggered in the SHIPPED app through a TEST-MODE-ONLY CLI hook (--smoke-vpn-report, --smoke-vpn-scenario); inert unless --test-mode (isolated disposable profile) is present. Production files touched: src/Gannet.Shell/App.xaml.cs (dispatch) and new src/Gannet.Shell/VpnSmoke.cs. Adapter loss/restore/Unknown observations are INJECTED test-mode events (INJECTED_SOURCE), NOT real NIC down/up. The torrent, engine, Gate decision, engine restart/pause/resume and read-back are all real.

