# DP-96-08 — observed (REAL-ENGINE)

Verbatim extract from `docs/evidence/TASK-0.96/integration/Q96-engine-proofs.json` → `dp["DP-08"]`. Generated from the shipped app's own smoke report, profile journal/settings store and DeskPet foreground UIA inspection. No interpretation added here. NO self-acceptance; owner acceptance pending.

```json
{
  "tier": "REAL-ENGINE",
  "composition": "shipped",
  "composition_qualifier": "shipped",
  "captured_utc": "2026-11-22T21:43:28Z",
  "claim": "DP-08 real display preference persists/applies: --smoke-speedgraph-display on -> shipped static edge -> persisted ShowSpeedGraph=true, journal display_toggled, panel/graph visible (DeskPet UIA readback).",
  "verdict": "PASS",
  "reason": "MEASURED + READBACK: display=on -> DISPLAY_REQUEST_CREATED=true, DISPLAY_EDGE_SUBSCRIBER_COUNT=1, LAST_DISPLAY_VISIBLE=true, DISPLAY_IS_USER_INITIATED=true, DISPLAY_REQUEST_COUNT_DELTA=1, CANVAS_VISIBILITY_AFTER_TOGGLE=Visible, SHOW_SPEED_GRAPH_PERSISTED=true (read back from speed-graph.json); display=off -> LAST_DISPLAY_VISIBLE=false, CANVAS_VISIBILITY_AFTER_TOGGLE=Collapsed, SHOW_SPEED_GRAPH_PERSISTED=false. In every engine scenario the journal contains exactly one speedgraph.display_toggled row carrying new_charting_engine=false, mainwindow_rewrite=false, no_rebind=true. DeskPet foreground UIA toggled the real SpeedDisplayToggle twice (off then on); the journal appended two display_toggled rows with source=\"speed-graph-panel\" and visible=false/true, and screenshots show the canvas collapsing and re-expanding. No automatic display mutation from sample events.",
  "measured": {
    "source_anchors": "SettingsService.cs:202 SpeedGraph = new SpeedGraphHost(ProfileRoot.Root, _journal); :366 public SpeedGraphHost SpeedGraph { get; } — shipped composition root. MainWindow.xaml.cs:2688-2693 OnLoaded registers _manager.Rows.CollectionChanged -> OnSpeedGraphRowsCollectionChanged and subscribes every existing row; :2492-2512 Rows.CollectionChanged -> SubscribeSpeedGraphRow -> handler forwards ONLY PropertyChanged(\"SpeedText\") to SpeedGraphHost.OnSpeedTextChanged; :2465-2478 OnOpenSpeedGraph opens the new panel via PANEL-SPEED-GRAPH-MENU; :2485-2490 OnSpeedGraphDisplayToggleRequested consumes the shipped static edge and calls only the panel's own SetGraphVisible. SpeedGraphHost.cs:31-39 composition root (SpeedStore + SpeedGraphService + static DisplayToggleRequested edge); :49-63 event-driven OnSpeedTextChanged (parse -> RecordSample -> Prune on the same event); :67-90 parser for shipped HumanRate strings; :94-96 user-initiated RequestDisplay. Core/SpeedGraph/SpeedGraphService.cs:55-72 RecordSample journals speedgraph.sample_processed with source=\"PropertyChanged(SpeedText)\", polling=false, new_charting_engine=false and raises SamplePublished; :76-95 Prune journals speedgraph.history_pruned; :98-112 RequestDisplay journals speedgraph.display_toggled. Core/SpeedGraph/SpeedStore.cs:47-81 TrySave persists the config atomically. Views/SpeedGraphPanel.xaml.cs:84-118 renders built-in Polyline points ONLY on SamplePublished from the bounded Snapshot() — no DispatcherTimer, no periodic read.",
    "persistence_path_disclosure": "The test-mode hook calls the SHIPPED host.ApplyConfigNow(Config with { ShowSpeedGraph = visible }) -> SpeedStore.TrySave; no new persistence code and no mutation of production profile. The panel's normal UI toggle applies visibility through the shipped static edge; the config-store write is exercised through the shipped path only.",
    "scenario-wired": {
      "scenario": "scenario-wired",
      "captured_utc": "2026-11-22T21:43:28Z",
      "ended_utc": "2026-11-22T21:43:32Z",
      "profile": "C:\\Users\\Akash\\AppData\\Local\\Temp\\Gannet-TestRuns\\2319e1187c08408dbafbff857c51dbdf",
      "shipped_exe": "C:\\Users\\Akash\\AppData\\Local\\Temp\\opencode\\q96-engine-shipped\\Gannet.Shell.exe",
      "shipped_exe_sha256": "8068ae074984a202a88673c22bc1d6c480ec921761031845da120487f62fa606",
      "shipped_shell_dll_sha256": "5317e6d792df012226b337ff36d7933cfdb40f049f0596808d576865eeb36e0c",
      "shipped_core_dll_sha256": "e52dae0df74a8635da24c9631af3cd226c2971e63b793ab9e371d06cb9a40ac8",
      "cli": "--test-mode --test-profile C:\\Users\\Akash\\AppData\\Local\\Temp\\Gannet-TestRuns\\2319e1187c08408dbafbff857c51dbdf --smoke-speedgraph-report C:\\Users\\Akash\\AppData\\Local\\Temp\\Gannet-TestRuns\\2319e1187c08408dbafbff857c51dbdf\\scenario-wired-report.json --smoke-speedgraph-sample 1572864 --smoke-speedgraph-display on",
      "app_pid": 30968,
      "report_path": "C:\\Users\\Akash\\AppData\\Local\\Temp\\Gannet-TestRuns\\2319e1187c08408dbafbff857c51dbdf\\scenario-wired-report.json",
      "hook_report": {
        "HOOK": "SpeedGraphSmoke/AutoSmokeSpeedGraphReport",
        "HOOK_REVISION": "TASK-0.96/F26 (test-mode-only: shipped host + row event + static edge)",
        "PROFILE_ROOT": "C:\\Users\\Akash\\AppData\\Local\\Temp\\Gannet-TestRuns\\2319e1187c08408dbafbff857c51dbdf",
        "TEST_MODE_ENABLED": true,
        "SAMPLE_ARG": 1572864,
        "DISPLAY_ARG": "on",
        "INJECTED_SOURCE": "test-mode injected bytes-per-second via --smoke-speedgraph-sample, formatted into a shipped-style SpeedText string and routed through the SHIPPED SpeedGraphHost.OnSpeedTextChanged parser. The real-forwarding probe writes that value into a REAL DownloadRow's shipped SpeedText backing field and invokes the shipped OnPropertyChanged(\"SpeedText\") — VALUE ONLY is injected; the event, the MainWindow per-row forwarder, the parser/recorder, the static display edge and the WPF Polyline render are all real shipped code. The prune probe passes an explicit future timestamp to exercise the bounded window — that is a test-mode clock argument, not a polling loop.",
        "NO_POLLING_LOOP": true,
        "NO_TIMER": true,
        "NO_NEW_CHARTING_ENGINE": true,
        "NO_NEW_ENGINE_CLASS": true,
        "NO_MAINWINDOW_XAML_REWRITE": true,
        "NO_AT13_REBIND": true,
        "NO_C1_CONTRIBUTOR": true,
        "NO_GATE_ACTION": true,
        "HONEST_LIMITS_VERBATIM": "No shipped speed history buffer or chart control existed in Gannet. This feature adds ONLY an event-driven sampler on the existing DownloadRow.PropertyChanged(\"SpeedText\") event, a bounded in-memory ring buffer (HistoryWindowSeconds), and minimal rendering with built-in WPF shapes (Polyline/Canvas). It adds no new charting engine/library, no engine class, no timers, no polling loop, no MainWindow.xaml structural rewrite, and no rebind of existing AutomationIds (AT-13). The graph reflects only speed values the existing pipeline reports via SpeedText — never invented samples. Display visibility is user-initiated; default behavior is unchanged, and the graph shows only the configured bounded window of real samples.",
        "SOURCE_ANCHORS": "SettingsService.cs -> SpeedGraphHost (composition root); MainWindow.xaml.cs Rows.CollectionChanged -> per-row PropertyChanged(SpeedText) -> SpeedGraphHost.OnSpeedTextChanged -> SpeedGraphService.RecordSample/Prune; SpeedGraphPanel -> SpeedGraphHost.RequestDisplay -> SpeedGraphHost.DisplayToggleRequested -> MainWindow.OnSpeedGraphDisplayToggleRequested -> SpeedGraphPanel.SetGraphVisible; MainWindow.xaml PANEL-SPEED-GRAPH-MENU -> OnOpenSpeedGraph.",
        "HOST_WIRED": true,
        "MASTER_ENABLED": true,
        "CONFIG_VALID": true,
        "STORE_EXISTS": false,
        "PANEL_OPENED": true,
        "SAMPLE_SOURCE": "injected-sample",
        "SAMPLE_ROW_ID": "smoke:injected-row",
        "SAMPLE_SPEED_TEXT": "1.5 MB/s",
        "PARSE_OK": true,
        "PARSED_BYTES_PER_SECOND": 1572864,
        "SAMPLE_RECORD_CREATED": true,
        "SAMPLE_COUNT_BEFORE": 0,
        "SAMPLE_COUNT_AFTER": 1,
        "LAST_SAMPLE_EVENT_ID": "speedgraph:sample-19a08706c0124d9d9ee5e43cc2e42251",
        "LAST_SAMPLE_BUFFER_COUNT": 1,
        "PRUNE_REMOVED": 1,
        "BUFFER_COUNT_AFTER_PRUNE": 0,
        "PRUNE_COUNT_TOTAL": 1,
        "HISTORY_WINDOW_SECONDS": 60,
        "NO_SAMPLE_BUFFER_DELTA": 0,
        "DISPLAY_REQUEST_CREATED": true,
        "DISPLAY_EDGE_SUBSCRIBER_COUNT": 1,
        "LAST_DISPLAY_SOURCE": "smoke-speedgraph-hook",
        "LAST_DISPLAY_VISIBLE": true,
        "DISPLAY_IS_USER_INITIATED": true,
        "DISPLAY_REQUEST_COUNT_DELTA": 1,
        "REAL_EVENT_SOURCE_TEXT": "1.5 MB/s",
        "REAL_EVENT_SOURCE_LABEL": "INJECTED_SOURCE (value only): the speed string is written into a real DownloadRow's shipped SpeedText backing field; the PropertyChanged event, per-row forwarder, parser, recorder, static display edge and WPF Polyline render are real shipped code.",
        "REAL_EVENT_DISPATCHED": true,
        "REAL_FORWARD_HANDLER_COUNT": 1,
        "REAL_EVENT_SAMPLE_COUNT_DELTA": 1,
        "REAL_EVENT_LAST_SAMPLE_EVENT_ID": "speedgraph:sample-6bdef9f2e5bd488d92f9b3947fd8bcdb",
        "POLYLINE_POINT_COUNT": 1,
        "CANVAS_VISIBILITY_AFTER_TOGGLE": "Visible",
        "SHOW_SPEED_GRAPH_PERSISTED": true,
        "JOURNAL_KIND_COUNTS": {
          "speedgraph_display_toggled": 1,
          "speedgraph_sample_processed": 2,
          "speedgraph_history_pruned": 1,
          "speedgraph_config_changed": 2,
          "speedgraph_flag_changed": 1,
          "speedgraph_recovered": 0,
          "speedgraph_invalid_store": 0
        },
        "JOURNAL_EMISSION_COUNT": 6,
        "DONE": 1
      },
      "journal_at_report": {
        "_files": [
          "C:\\Users\\Akash\\AppData\\Local\\Temp\\Gannet-TestRuns\\2319e1187c08408dbafbff857c51dbdf\\journal\\observer-journal.db",
          "C:\\Users\\Akash\\AppData\\Local\\Temp\\Gannet-TestRuns\\2319e1187c08408dbafbff857c51dbdf\\journal\\observer-journal.db-shm",
          "C:\\Users\\Akash\\AppData\\Local\\Temp\\Gannet-TestRuns\\2319e1187c08408dbafbff857c51dbdf\\journal\\observer-journal.db-wal"
        ],
        "_tables": {
          "observer-journal.db": [
            "events",
            "sqlite_sequence"
          ]
        },
        "observer-journal.db": {
          "caps.contributor_registered": 5,
          "caps.debounce_hold": 3,
          "observer.state.changed": 1,
          "resolver.capability": 1,
          "speedgraph.config_changed": 2,
          "speedgraph.display_toggled": 1,
          "speedgraph.flag_changed": 1,
          "speedgraph.history_pruned": 1,
          "speedgraph.sample_processed": 2,
          "torrent.added": 1
        },
        "observer-journal.db_rows": {
          "speedgraph": [
            {
              "ts_utc": "2026-11-22T21:43:30.3402153+00:00",
              "torrent_id": "speedgraph:sample-19a08706c0124d9d9ee5e43cc2e42251",
              "actor": "user",
              "evidence_json": "{\"row_id\":\"smoke:injected-row\",\"bytes_per_second\":1572864,\"source\":\"PropertyChanged(SpeedText)\",\"polling\":false,\"new_charting_engine\":false}"
            },
            {
              "ts_utc": "2026-11-22T21:43:30.3439505+00:00",
              "torrent_id": "speedgraph:all",
              "actor": "user",
              "evidence_json": "{\"removed\":1,\"retained\":0,\"window_seconds\":60}"
            },
            {
              "ts_utc": "2026-11-22T21:43:30.3457612+00:00",
              "torrent_id": "speedgraph:no-sample-765da2b6274f41f88d05b956279e850f",
              "actor": "user",
              "evidence_json": "{\"flag\":\"default_behavior\",\"reason\":\"no-sample\"}"
            },
            {
              "ts_utc": "2026-11-22T21:43:30.3474440+00:00",
              "torrent_id": "speedgraph:display-3c63285064f448e5b5ac271bd30d282b",
              "actor": "user",
              "evidence_json": "{\"visible\":true,\"source\":\"smoke-speedgraph-hook\",\"new_charting_engine\":false,\"mainwindow_rewrite\":false,\"no_rebind\":true}"
            },
            {
              "ts_utc": "2026-11-22T21:43:30.3672326+00:00",
              "torrent_id": "speedgraph:sample-6bdef9f2e5bd488d92f9b3947fd8bcdb",
              "actor": "user",
              "evidence_json": "{\"row_id\":\"smoke-speedgraph-real-row.bin\",\"bytes_per_second\":1572864,\"source\":\"PropertyChanged(SpeedText)\",\"polling\":false,\"new_charting_engine\":false}"
            },
            {
              "ts_utc": "2026-11-22T21:43:30.3683457+00:00",
              "torrent_id": "speedgraph:all",
              "actor": "user",
              "evidence_json": "{\"event_kind\":\"config_set\",\"valid\":true}"
            },
            {
              "ts_utc": "2026-11-22T21:43:30.3714649+00:00",
              "torrent_id": null,
              "actor": "system",
              "evidence_json": "{\"event_kind\":\"saved\",\"version\":1}"
            }
          ]
        }
      },
      "journal_after_3s_idle": {
        "_files": [
          "C:\\Users\\Akash\\AppData\\Local\\Temp\\Gannet-TestRuns\\2319e1187c08408dbafbff857c51dbdf\\journal\\observer-journal.db",
          "C:\\Users\\Akash\\AppData\\Local\\Temp\\Gannet-TestRuns\\2319e1187c08408dbafbff857c51dbdf\\journal\\observer-journal.db-shm",
          "C:\\Users\\Akash\\AppData\\Local\\Temp\\Gannet-TestRuns\\2319e1187c08408dbafbff857c51dbdf\\journal\\observer-journal.db-wal"
        ],
        "_tables": {
          "observer-journal.db": [
            "events",
            "sqlite_sequence"
          ]
        },
        "observer-journal.db": {
          "caps.contributor_registered": 5,
          "caps.debounce_hold": 3,
          "observer.state.changed": 1,
          "resolver.capability": 1,
          "speedgraph.config_changed": 2,
          "speedgraph.display_toggled": 1,
          "speedgraph.flag_changed": 1,
          "speedgraph.history_pruned": 1,
          "speedgraph.sample_processed": 2,
          "torrent.added": 1
        },
        "observer-journal.db_rows": {
          "speedgraph": [
            {
              "ts_utc": "2026-11-22T21:43:30.3402153+00:00",
              "torrent_id": "speedgraph:sample-19a08706c0124d9d9ee5e43cc2e42251",
              "actor": "user",
              "evidence_json": "{\"row_id\":\"smoke:injected-row\",\"bytes_per_second\":1572864,\"source\":\"PropertyChanged(SpeedText)\",\"polling\":false,\"new_charting_engine\":false}"
            },
            {
              "ts_utc": "2026-11-22T21:43:30.3439505+00:00",
              "torrent_id": "speedgraph:all",
              "actor": "user",
              "evidence_json": "{\"removed\":1,\"retained\":0,\"window_seconds\":60}"
            },
            {
              "ts_utc": "2026-11-22T21:43:30.3457612+00:00",
              "torrent_id": "speedgraph:no-sample-765da2b6274f41f88d05b956279e850f",
              "actor": "user",
              "evidence_json": "{\"flag\":\"default_behavior\",\"reason\":\"no-sample\"}"
            },
            {
              "ts_utc": "2026-11-22T21:43:30.3474440+00:00",
              "torrent_id": "speedgraph:display-3c63285064f448e5b5ac271bd30d282b",
              "actor": "user",
              "evidence_json": "{\"visible\":true,\"source\":\"smoke-speedgraph-hook\",\"new_charting_engine\":false,\"mainwindow_rewrite\":false,\"no_rebind\":true}"
            },
            {
              "ts_utc": "2026-11-22T21:43:30.3672326+00:00",
              "torrent_id": "speedgraph:sample-6bdef9f2e5bd488d92f9b3947fd8bcdb",
              "actor": "user",
              "evidence_json": "{\"row_id\":\"smoke-speedgraph-real-row.bin\",\"bytes_per_second\":1572864,\"source\":\"PropertyChanged(SpeedText)\",\"polling\":false,\"new_charting_engine\":false}"
            },
            {
              "ts_utc": "2026-11-22T21:43:30.3683457+00:00",
              "torrent_id": "speedgraph:all",
              "actor": "user",
              "evidence_json": "{\"event_kind\":\"config_set\",\"valid\":true}"
            },
            {
              "ts_utc": "2026-11-22T21:43:30.3714649+00:00",
              "torrent_id": null,
              "actor": "system",
              "evidence_json": "{\"event_kind\":\"saved\",\"version\":1}"
            }
          ]
        }
      },
      "journal_unchanged_across_idle": true,
      "persisted_profile_snapshot": {
        "settings.json": {
          "DefaultConnections": 8,
          "MaxConcurrentDownloads": 3,
          "DefaultDirectory": "C:\\Users\\Akash\\AppData\\Local\\Temp\\Gannet-TestRuns\\2319e1187c08408dbafbff857c51dbdf\\downloads",
          "ForceCaptureKey": "ctrl",
          "PreventCaptureKey": "alt",
          "TempDirectory": "",
          "FirstRunDone": true,
          "ShowTipsOnStartup": true,
          "NextTipIndex": 0,
          "AutoStartWithWindows": false,
          "ClipboardMonitoring": true,
          "CompactRowDensity": false,
          "ProxyProfiles": [],
          "DefaultProxyProfile": "",
          "SavedLogins": [],
          "CategoryTree": [],
          "LibraryAdditionalCategories": [],
          "DownloadOrganizationEnabled": true,
          "OrganizationRoot": "",
          "OrganizationFolderNames": {},
          "AllowCustomSaveLocations": true,
          "SpeedLimitKbPerSec": 0,
          "BytesQuotaPerDay": 0,
          "BytesToday": 0,
          "QuotaDayStamp": "2026-11-23",
          "ScheduleIdleEnabled": false,
          "ScheduleIdleMinutes": 1,
          "ScheduleDailyEnabled": false,
          "ScheduleDailyTime": "",
          "LastScheduleTriggerDate": "",
          "ScheduleAfterAction": "none",
          "TableLayout": {
            "Order": [],
            "Hidden": [
              "progress",
              "cat",
              "conns",
              "savepath",
              "referrer",
              "parent"
            ],
            "Widths": {},
            "SortId": null,
            "SortAsc": true
          },
          "CloseToTray": false,
          "MinimizeToTray": false,
          "HasSeenCloseToTrayNotification": false,
          "ConfirmExitWhenDownloading": true,
          "DropTargetVisible": false,
          "ScheduledPainters": [],
          "WindowLeft": null,
          "WindowTop": null,
          "WindowWidth": null,
          "WindowHeight": null,
          "WindowMaximized": false,
          "NamedQueues": [
            "Synchronization queue"
          ],
          "Queues": [
            {
              "Name": "General",
              "IsPeriodic": false,
              "StartTime": "",
              "StopTime": "",
              "PeriodMinutes": 60,
              "RetryLimit": 0,
              "AfterAction": "none",
              "AfterActionFile": "",
              "ForceClose": false,
              "WakeToStart": true,
              "LastStartDay": ""
            },
            {
              "Name": "Synchronization queue",
              "IsPeriodic": true,
              "StartTime": "",
              "StopTime": "",
              "PeriodMinutes": 60,
              "RetryLimit": 0,
              "AfterAction": "none",
              "AfterActionFile": "",
              "ForceClose": false,
              "WakeToStart": true,
              "LastStartDay": ""
            }
          ],
          "UrlHistory": [],
          "CompletedFileAction": "none",
          "ConfirmDeleteFiles": true,
          "StartImmediatelyWhileInfo": false,
          "ShowStartDialog": true,
          "AddToQueueOnly": false,
          "ManualUserAgent": "",
          "CaptureRules": {
            "FileTypes": [
              "mp4",
              "webm",
              "mkv",
              "mov",
              "m4v",
              "avi",
              "flv",
              "wmv",
              "ts",
              "ogv",
              "mp3",
              "m4a",
              "aac",
              "opus",
              "ogg",
              "oga",
              "wav",
              "flac",
              "wma",
              "srt",
              "vtt",
              "sub",
              "ass",
              "ttml",
              "dfxp",
              "lrc",
              "pdf",
              "doc",
              "docx",
              "xls",
              "xlsx",
              "ppt",
              "pptx",
              "txt",
              "epub",
              "mobi",
              "azw3",
              "zip",
              "rar",
              "7z",
              "tar",
              "gz",
              "tgz",
              "bz2",
              "xz",
              "iso",
              "exe",
              "msi",
              "msix",
              "appx",
              "apk",
              "dmg",
              "pkg",
              "deb",
              "rpm",
              "torrent"
            ],
            "ExcludedSites": [],
            "ExcludedAddresses": []
          },
          "MediaPanelMinSizeMb": 1,
          "MediaPanelAllowTs": false,
          "IgnoreModificationTimeOnResume": false,
          "DuplicateLinkPolicy": "ask",
          "ServerExceptions": [],
          "Sounds": {
            "DownloadComplete": {
              "Enabled": false,
              "SoundPath": ""
            },
            "DownloadFailed": {
              "Enabled": false,
              "SoundPath": ""
            },
            "DownloadStarted": {
              "Enabled": false,
              "SoundPath": ""
            },
            "DownloadPaused": {
              "Enabled": false,
              "SoundPath": ""
            },
            "DownloadResumed": {
              "Enabled": false,
              "SoundPath": ""
            },
            "QueueStarted": {
              "Enabled": false,
              "SoundPath": ""
            },
            "QueueStopped": {
              "Enabled": false,
              "SoundPath": ""
            }
          },
          "PlayCompletionSound": false,
          "ApplyServerTimestamp": false,
          "AvEnabled": false,
          "AvCommand": "",
          "AvParameters": "{file}",
          "ProgressStartView": "minimized",
          "ShowDownloadCompleteDialog": false,
          "TorrentPayloadAsDefault": true,
          "Torrents": {
            "SchemaVersion": 1,
            "TorrentLinksAsPayload": true,
            "LinkFollowMode": 2,
            "AfterMetadataAction": 0,
            "AutoStartAfterSelection": false,
            "AutoStartSizeLimitBytes": 2147483648,
            "MetadataHintTimeoutSeconds": 45,
            "MetadataCancelTimeoutSeconds": 300,
            "KeepFetchedMetadata": true,
            "ReverifyExistingData": 1,
            "FileAllocation": 0,
            "AutoFileAllocationByVolume": true,
            "PortMode": 0,
            "ListenPortMin": 6881,
            "ListenPortMax": 6999,
            "FixedTcpPort": 6881,
            "FixedUdpPort": 6881,
            "EnableDht": true,
            "EnableDht6": false,
            "EnablePeerExchange": true,
            "EnableLocalPeerDiscovery": false,
            "BindInterface": "",
            "BoundNetworkAdapterId": "",
            "BoundNetworkAdapterName": "",
            "MaxPeersPerTorrent": 55,
            "RequestPeerSpeedLimitKbps": 50,
            "FallbackTrackers": "",
            "ExcludedTrackers": "",
            "TrackerConnectTimeoutSeconds": 60,
            "EncryptionMode": 0,
            "OverallDownloadLimitBytes": 0,
            "OverallUploadLimitBytes": 0,
            "PerTorrentUploadLimitBytes": 0,
            "PerTorrentDownloadLimitBytes": 0,
            "ConcurrentTorrents": 0,
            "StallTimeoutSeconds": 0,
            "SeedGoal": 0,
            "SeedRatio": 1,
            "SeedTimeMinutes": 0,
            "PrivateSeedGoal": 0,
            "PrivateSeedRatio": 1,
            "SelectedPreset": 0,
            "LineSpeedMbps": 0,
            "SpeedScheduleEnabled": false,
            "AlternateOverallDownloadLimitBytes": 0,
            "AlternateOverallUploadLimitBytes": 0,
            "SpeedScheduleStartMinutes": 540,
            "SpeedScheduleEndMinutes": 1020,
            "SpeedScheduleDays": 127,
            "SeedDetachFromQueue": true,
            "SeedCompletionAction": 0,
            "TorrentFileFolder": "",
            "MetadataCacheFolder": "",
            "MetadataUnusedDays": 90,
            "FreeSpaceReserveBytes": 1073741824,
            "ControlFileSaveIntervalSeconds": 60,
            "DiskCacheMegabytes": 16,
            "DhtRoutingTableFile": "",
            "MaxOpenFiles": 100,
            "TrackerIntervalSeconds": 0,
            "TrackerTimeoutSeconds": 60,
            "PreviewPriority": 0,
            "DisableIpv6": false,
            "WatchFolderEnabled": false,
            "WatchFolderPath": ""
          },
          "ShutdownWhenAllComplete": false,
          "UiLanguage": "",
          "AppearanceFontFamily": "Segoe UI",
          "AppearanceFontSize": 0,
          "AppearanceTheme": "dark",
          "UiMode": "all",
          "ToolbarStyle": 1,
          "ToolbarItems": [
            "resume",
            "stop",
            "clear-completed",
            "grabber",
            "import",
            "export",
            "appearance",
            "settings"
          ],
          "ConnectionProfile": "auto",
          "ProxyProfileHttp": "",
          "ProxyProfileHttps": "",
          "ProxyProfileFtp": "",
          "ProxyProfileSocks": "",
          "UseSystemProxy": false,
          "QuotaWindow": "day",
          "BytesThisHour": 0,
          "QuotaHourStamp": "",
          "CategoryDirMemory": true,
          "CategoryDirOverrides": {},
          "BrowserTargets": [],
          "UpdateFeedUrl": "",
          "CheckForUpdatesDaily": false,
          "LastUpdateCheckUtc": null,
          "GrabberProjects": []
        },
        "speed-graph.json": {
          "Version": 1,
          "MasterEnabled": true,
          "ShowSpeedGraph": true,
          "HistoryWindowSeconds": 60,
          "IsValid": true
        }
      },
      "process_stop": "taskkill_pid_tree"
    },
    "scenario-display-off": {
      "scenario": "scenario-display-off",
      "captured_utc": "2026-11-22T21:44:03Z",
      "ended_utc": "2026-11-22T21:44:06Z",
      "profile": "C:\\Users\\Akash\\AppData\\Local\\Temp\\Gannet-TestRuns\\d46a9358816d45549d8e0b29a132749b",
      "shipped_exe": "C:\\Users\\Akash\\AppData\\Local\\Temp\\opencode\\q96-engine-shipped\\Gannet.Shell.exe",
      "shipped_exe_sha256": "8068ae074984a202a88673c22bc1d6c480ec921761031845da120487f62fa606",
      "shipped_shell_dll_sha256": "5317e6d792df012226b337ff36d7933cfdb40f049f0596808d576865eeb36e0c",
      "shipped_core_dll_sha256": "e52dae0df74a8635da24c9631af3cd226c2971e63b793ab9e371d06cb9a40ac8",
      "cli": "--test-mode --test-profile C:\\Users\\Akash\\AppData\\Local\\Temp\\Gannet-TestRuns\\d46a9358816d45549d8e0b29a132749b --smoke-speedgraph-report C:\\Users\\Akash\\AppData\\Local\\Temp\\Gannet-TestRuns\\d46a9358816d45549d8e0b29a132749b\\scenario-display-off-report.json --smoke-speedgraph-sample 524288 --smoke-speedgraph-display off",
      "app_pid": 35720,
      "report_path": "C:\\Users\\Akash\\AppData\\Local\\Temp\\Gannet-TestRuns\\d46a9358816d45549d8e0b29a132749b\\scenario-display-off-report.json",
      "hook_report": {
        "HOOK": "SpeedGraphSmoke/AutoSmokeSpeedGraphReport",
        "HOOK_REVISION": "TASK-0.96/F26 (test-mode-only: shipped host + row event + static edge)",
        "PROFILE_ROOT": "C:\\Users\\Akash\\AppData\\Local\\Temp\\Gannet-TestRuns\\d46a9358816d45549d8e0b29a132749b",
        "TEST_MODE_ENABLED": true,
        "SAMPLE_ARG": 524288,
        "DISPLAY_ARG": "off",
        "INJECTED_SOURCE": "test-mode injected bytes-per-second via --smoke-speedgraph-sample, formatted into a shipped-style SpeedText string and routed through the SHIPPED SpeedGraphHost.OnSpeedTextChanged parser. The real-forwarding probe writes that value into a REAL DownloadRow's shipped SpeedText backing field and invokes the shipped OnPropertyChanged(\"SpeedText\") — VALUE ONLY is injected; the event, the MainWindow per-row forwarder, the parser/recorder, the static display edge and the WPF Polyline render are all real shipped code. The prune probe passes an explicit future timestamp to exercise the bounded window — that is a test-mode clock argument, not a polling loop.",
        "NO_POLLING_LOOP": true,
        "NO_TIMER": true,
        "NO_NEW_CHARTING_ENGINE": true,
        "NO_NEW_ENGINE_CLASS": true,
        "NO_MAINWINDOW_XAML_REWRITE": true,
        "NO_AT13_REBIND": true,
        "NO_C1_CONTRIBUTOR": true,
        "NO_GATE_ACTION": true,
        "HONEST_LIMITS_VERBATIM": "No shipped speed history buffer or chart control existed in Gannet. This feature adds ONLY an event-driven sampler on the existing DownloadRow.PropertyChanged(\"SpeedText\") event, a bounded in-memory ring buffer (HistoryWindowSeconds), and minimal rendering with built-in WPF shapes (Polyline/Canvas). It adds no new charting engine/library, no engine class, no timers, no polling loop, no MainWindow.xaml structural rewrite, and no rebind of existing AutomationIds (AT-13). The graph reflects only speed values the existing pipeline reports via SpeedText — never invented samples. Display visibility is user-initiated; default behavior is unchanged, and the graph shows only the configured bounded window of real samples.",
        "SOURCE_ANCHORS": "SettingsService.cs -> SpeedGraphHost (composition root); MainWindow.xaml.cs Rows.CollectionChanged -> per-row PropertyChanged(SpeedText) -> SpeedGraphHost.OnSpeedTextChanged -> SpeedGraphService.RecordSample/Prune; SpeedGraphPanel -> SpeedGraphHost.RequestDisplay -> SpeedGraphHost.DisplayToggleRequested -> MainWindow.OnSpeedGraphDisplayToggleRequested -> SpeedGraphPanel.SetGraphVisible; MainWindow.xaml PANEL-SPEED-GRAPH-MENU -> OnOpenSpeedGraph.",
        "HOST_WIRED": true,
        "MASTER_ENABLED": true,
        "CONFIG_VALID": true,
        "STORE_EXISTS": false,
        "PANEL_OPENED": true,
        "SAMPLE_SOURCE": "injected-sample",
        "SAMPLE_ROW_ID": "smoke:injected-row",
        "SAMPLE_SPEED_TEXT": "512.0 KB/s",
        "PARSE_OK": true,
        "PARSED_BYTES_PER_SECOND": 524288,
        "SAMPLE_RECORD_CREATED": true,
        "SAMPLE_COUNT_BEFORE": 0,
        "SAMPLE_COUNT_AFTER": 1,
        "LAST_SAMPLE_EVENT_ID": "speedgraph:sample-0bf9195f091c4d9dbd27136d116f5004",
        "LAST_SAMPLE_BUFFER_COUNT": 1,
        "PRUNE_REMOVED": 1,
        "BUFFER_COUNT_AFTER_PRUNE": 0,
        "PRUNE_COUNT_TOTAL": 1,
        "HISTORY_WINDOW_SECONDS": 60,
        "NO_SAMPLE_BUFFER_DELTA": 0,
        "DISPLAY_REQUEST_CREATED": true,
        "DISPLAY_EDGE_SUBSCRIBER_COUNT": 1,
        "LAST_DISPLAY_SOURCE": "smoke-speedgraph-hook",
        "LAST_DISPLAY_VISIBLE": false,
        "DISPLAY_IS_USER_INITIATED": true,
        "DISPLAY_REQUEST_COUNT_DELTA": 1,
        "REAL_EVENT_SOURCE_TEXT": "512.0 KB/s",
        "REAL_EVENT_SOURCE_LABEL": "INJECTED_SOURCE (value only): the speed string is written into a real DownloadRow's shipped SpeedText backing field; the PropertyChanged event, per-row forwarder, parser, recorder, static display edge and WPF Polyline render are real shipped code.",
        "REAL_EVENT_DISPATCHED": true,
        "REAL_FORWARD_HANDLER_COUNT": 1,
        "REAL_EVENT_SAMPLE_COUNT_DELTA": 1,
        "REAL_EVENT_LAST_SAMPLE_EVENT_ID": "speedgraph:sample-d67160fa22e34902abd49747253cea58",
        "POLYLINE_POINT_COUNT": 1,
        "CANVAS_VISIBILITY_AFTER_TOGGLE": "Collapsed",
        "SHOW_SPEED_GRAPH_PERSISTED": false,
        "JOURNAL_KIND_COUNTS": {
          "speedgraph_display_toggled": 1,
          "speedgraph_sample_processed": 2,
          "speedgraph_history_pruned": 1,
          "speedgraph_config_changed": 1,
          "speedgraph_flag_changed": 1,
          "speedgraph_recovered": 0,
          "speedgraph_invalid_store": 0
        },
        "JOURNAL_EMISSION_COUNT": 5,
        "DONE": 1
      },
      "journal_at_report": {
        "_files": [
          "C:\\Users\\Akash\\AppData\\Local\\Temp\\Gannet-TestRuns\\d46a9358816d45549d8e0b29a132749b\\journal\\observer-journal.db",
          "C:\\Users\\Akash\\AppData\\Local\\Temp\\Gannet-TestRuns\\d46a9358816d45549d8e0b29a132749b\\journal\\observer-journal.db-shm",
          "C:\\Users\\Akash\\AppData\\Local\\Temp\\Gannet-TestRuns\\d46a9358816d45549d8e0b29a132749b\\journal\\observer-journal.db-wal"
        ],
        "_tables": {
          "observer-journal.db": [
            "events",
            "sqlite_sequence"
          ]
        },
        "observer-journal.db": {
          "caps.contributor_registered": 5,
          "caps.debounce_hold": 3,
          "observer.state.changed": 1,
          "resolver.capability": 1,
          "speedgraph.config_changed": 1,
          "speedgraph.display_toggled": 1,
          "speedgraph.flag_changed": 1,
          "speedgraph.history_pruned": 1,
          "speedgraph.sample_processed": 2,
          "torrent.added": 1
        },
        "observer-journal.db_rows": {
          "speedgraph": [
            {
              "ts_utc": "2026-11-22T21:44:04.6992146+00:00",
              "torrent_id": "speedgraph:sample-0bf9195f091c4d9dbd27136d116f5004",
              "actor": "user",
              "evidence_json": "{\"row_id\":\"smoke:injected-row\",\"bytes_per_second\":524288,\"source\":\"PropertyChanged(SpeedText)\",\"polling\":false,\"new_charting_engine\":false}"
            },
            {
              "ts_utc": "2026-11-22T21:44:04.7038533+00:00",
              "torrent_id": "speedgraph:all",
              "actor": "user",
              "evidence_json": "{\"removed\":1,\"retained\":0,\"window_seconds\":60}"
            },
            {
              "ts_utc": "2026-11-22T21:44:04.7051690+00:00",
              "torrent_id": "speedgraph:no-sample-e5478b4773144299aaa6c2ec95df2d51",
              "actor": "user",
              "evidence_json": "{\"flag\":\"default_behavior\",\"reason\":\"no-sample\"}"
            },
            {
              "ts_utc": "2026-11-22T21:44:04.7060559+00:00",
              "torrent_id": "speedgraph:display-290d3cb0c8424988bd768e048547fceb",
              "actor": "user",
              "evidence_json": "{\"visible\":false,\"source\":\"smoke-speedgraph-hook\",\"new_charting_engine\":false,\"mainwindow_rewrite\":false,\"no_rebind\":true}"
            },
            {
              "ts_utc": "2026-11-22T21:44:04.7207395+00:00",
              "torrent_id": "speedgraph:sample-d67160fa22e34902abd49747253cea58",
              "actor": "user",
              "evidence_json": "{\"row_id\":\"smoke-speedgraph-real-row.bin\",\"bytes_per_second\":524288,\"source\":\"PropertyChanged(SpeedText)\",\"polling\":false,\"new_charting_engine\":false}"
            },
            {
              "ts_utc": "2026-11-22T21:44:04.7244982+00:00",
              "torrent_id": null,
              "actor": "system",
              "evidence_json": "{\"event_kind\":\"saved\",\"version\":1}"
            }
          ]
        }
      },
      "journal_after_3s_idle": {
        "_files": [
          "C:\\Users\\Akash\\AppData\\Local\\Temp\\Gannet-TestRuns\\d46a9358816d45549d8e0b29a132749b\\journal\\observer-journal.db",
          "C:\\Users\\Akash\\AppData\\Local\\Temp\\Gannet-TestRuns\\d46a9358816d45549d8e0b29a132749b\\journal\\observer-journal.db-shm",
          "C:\\Users\\Akash\\AppData\\Local\\Temp\\Gannet-TestRuns\\d46a9358816d45549d8e0b29a132749b\\journal\\observer-journal.db-wal"
        ],
        "_tables": {
          "observer-journal.db": [
            "events",
            "sqlite_sequence"
          ]
        },
        "observer-journal.db": {
          "caps.contributor_registered": 5,
          "caps.debounce_hold": 3,
          "observer.state.changed": 1,
          "resolver.capability": 1,
          "speedgraph.config_changed": 1,
          "speedgraph.display_toggled": 1,
          "speedgraph.flag_changed": 1,
          "speedgraph.history_pruned": 1,
          "speedgraph.sample_processed": 2,
          "torrent.added": 1
        },
        "observer-journal.db_rows": {
          "speedgraph": [
            {
              "ts_utc": "2026-11-22T21:44:04.6992146+00:00",
              "torrent_id": "speedgraph:sample-0bf9195f091c4d9dbd27136d116f5004",
              "actor": "user",
              "evidence_json": "{\"row_id\":\"smoke:injected-row\",\"bytes_per_second\":524288,\"source\":\"PropertyChanged(SpeedText)\",\"polling\":false,\"new_charting_engine\":false}"
            },
            {
              "ts_utc": "2026-11-22T21:44:04.7038533+00:00",
              "torrent_id": "speedgraph:all",
              "actor": "user",
              "evidence_json": "{\"removed\":1,\"retained\":0,\"window_seconds\":60}"
            },
            {
              "ts_utc": "2026-11-22T21:44:04.7051690+00:00",
              "torrent_id": "speedgraph:no-sample-e5478b4773144299aaa6c2ec95df2d51",
              "actor": "user",
              "evidence_json": "{\"flag\":\"default_behavior\",\"reason\":\"no-sample\"}"
            },
            {
              "ts_utc": "2026-11-22T21:44:04.7060559+00:00",
              "torrent_id": "speedgraph:display-290d3cb0c8424988bd768e048547fceb",
              "actor": "user",
              "evidence_json": "{\"visible\":false,\"source\":\"smoke-speedgraph-hook\",\"new_charting_engine\":false,\"mainwindow_rewrite\":false,\"no_rebind\":true}"
            },
            {
              "ts_utc": "2026-11-22T21:44:04.7207395+00:00",
              "torrent_id": "speedgraph:sample-d67160fa22e34902abd49747253cea58",
              "actor": "user",
              "evidence_json": "{\"row_id\":\"smoke-speedgraph-real-row.bin\",\"bytes_per_second\":524288,\"source\":\"PropertyChanged(SpeedText)\",\"polling\":false,\"new_charting_engine\":false}"
            },
            {
              "ts_utc": "2026-11-22T21:44:04.7244982+00:00",
              "torrent_id": null,
              "actor": "system",
              "evidence_json": "{\"event_kind\":\"saved\",\"version\":1}"
            }
          ]
        }
      },
      "journal_unchanged_across_idle": true,
      "persisted_profile_snapshot": {
        "settings.json": {
          "DefaultConnections": 8,
          "MaxConcurrentDownloads": 3,
          "DefaultDirectory": "C:\\Users\\Akash\\AppData\\Local\\Temp\\Gannet-TestRuns\\d46a9358816d45549d8e0b29a132749b\\downloads",
          "ForceCaptureKey": "ctrl",
          "PreventCaptureKey": "alt",
          "TempDirectory": "",
          "FirstRunDone": true,
          "ShowTipsOnStartup": true,
          "NextTipIndex": 0,
          "AutoStartWithWindows": false,
          "ClipboardMonitoring": true,
          "CompactRowDensity": false,
          "ProxyProfiles": [],
          "DefaultProxyProfile": "",
          "SavedLogins": [],
          "CategoryTree": [],
          "LibraryAdditionalCategories": [],
          "DownloadOrganizationEnabled": true,
          "OrganizationRoot": "",
          "OrganizationFolderNames": {},
          "AllowCustomSaveLocations": true,
          "SpeedLimitKbPerSec": 0,
          "BytesQuotaPerDay": 0,
          "BytesToday": 0,
          "QuotaDayStamp": "2026-11-23",
          "ScheduleIdleEnabled": false,
          "ScheduleIdleMinutes": 1,
          "ScheduleDailyEnabled": false,
          "ScheduleDailyTime": "",
          "LastScheduleTriggerDate": "",
          "ScheduleAfterAction": "none",
          "TableLayout": {
            "Order": [],
            "Hidden": [
              "progress",
              "cat",
              "conns",
              "savepath",
              "referrer",
              "parent"
            ],
            "Widths": {},
            "SortId": null,
            "SortAsc": true
          },
          "CloseToTray": false,
          "MinimizeToTray": false,
          "HasSeenCloseToTrayNotification": false,
          "ConfirmExitWhenDownloading": true,
          "DropTargetVisible": false,
          "ScheduledPainters": [],
          "WindowLeft": null,
          "WindowTop": null,
          "WindowWidth": null,
          "WindowHeight": null,
          "WindowMaximized": false,
          "NamedQueues": [
            "Synchronization queue"
          ],
          "Queues": [
            {
              "Name": "General",
              "IsPeriodic": false,
              "StartTime": "",
              "StopTime": "",
              "PeriodMinutes": 60,
              "RetryLimit": 0,
              "AfterAction": "none",
              "AfterActionFile": "",
              "ForceClose": false,
              "WakeToStart": true,
              "LastStartDay": ""
            },
            {
              "Name": "Synchronization queue",
              "IsPeriodic": true,
              "StartTime": "",
              "StopTime": "",
              "PeriodMinutes": 60,
              "RetryLimit": 0,
              "AfterAction": "none",
              "AfterActionFile": "",
              "ForceClose": false,
              "WakeToStart": true,
              "LastStartDay": ""
            }
          ],
          "UrlHistory": [],
          "CompletedFileAction": "none",
          "ConfirmDeleteFiles": true,
          "StartImmediatelyWhileInfo": false,
          "ShowStartDialog": true,
          "AddToQueueOnly": false,
          "ManualUserAgent": "",
          "CaptureRules": {
            "FileTypes": [
              "mp4",
              "webm",
              "mkv",
              "mov",
              "m4v",
              "avi",
              "flv",
              "wmv",
              "ts",
              "ogv",
              "mp3",
              "m4a",
              "aac",
              "opus",
              "ogg",
              "oga",
              "wav",
              "flac",
              "wma",
              "srt",
              "vtt",
              "sub",
              "ass",
              "ttml",
              "dfxp",
              "lrc",
              "pdf",
              "doc",
              "docx",
              "xls",
              "xlsx",
              "ppt",
              "pptx",
              "txt",
              "epub",
              "mobi",
              "azw3",
              "zip",
              "rar",
              "7z",
              "tar",
              "gz",
              "tgz",
              "bz2",
              "xz",
              "iso",
              "exe",
              "msi",
              "msix",
              "appx",
              "apk",
              "dmg",
              "pkg",
              "deb",
              "rpm",
              "torrent"
            ],
            "ExcludedSites": [],
            "ExcludedAddresses": []
          },
          "MediaPanelMinSizeMb": 1,
          "MediaPanelAllowTs": false,
          "IgnoreModificationTimeOnResume": false,
          "DuplicateLinkPolicy": "ask",
          "ServerExceptions": [],
          "Sounds": {
            "DownloadComplete": {
              "Enabled": false,
              "SoundPath": ""
            },
            "DownloadFailed": {
              "Enabled": false,
              "SoundPath": ""
            },
            "DownloadStarted": {
              "Enabled": false,
              "SoundPath": ""
            },
            "DownloadPaused": {
              "Enabled": false,
              "SoundPath": ""
            },
            "DownloadResumed": {
              "Enabled": false,
              "SoundPath": ""
            },
            "QueueStarted": {
              "Enabled": false,
              "SoundPath": ""
            },
            "QueueStopped": {
              "Enabled": false,
              "SoundPath": ""
            }
          },
          "PlayCompletionSound": false,
          "ApplyServerTimestamp": false,
          "AvEnabled": false,
          "AvCommand": "",
          "AvParameters": "{file}",
          "ProgressStartView": "minimized",
          "ShowDownloadCompleteDialog": false,
          "TorrentPayloadAsDefault": true,
          "Torrents": {
            "SchemaVersion": 1,
            "TorrentLinksAsPayload": true,
            "LinkFollowMode": 2,
            "AfterMetadataAction": 0,
            "AutoStartAfterSelection": false,
            "AutoStartSizeLimitBytes": 2147483648,
            "MetadataHintTimeoutSeconds": 45,
            "MetadataCancelTimeoutSeconds": 300,
            "KeepFetchedMetadata": true,
            "ReverifyExistingData": 1,
            "FileAllocation": 0,
            "AutoFileAllocationByVolume": true,
            "PortMode": 0,
            "ListenPortMin": 6881,
            "ListenPortMax": 6999,
            "FixedTcpPort": 6881,
            "FixedUdpPort": 6881,
            "EnableDht": true,
            "EnableDht6": false,
            "EnablePeerExchange": true,
            "EnableLocalPeerDiscovery": false,
            "BindInterface": "",
            "BoundNetworkAdapterId": "",
            "BoundNetworkAdapterName": "",
            "MaxPeersPerTorrent": 55,
            "RequestPeerSpeedLimitKbps": 50,
            "FallbackTrackers": "",
            "ExcludedTrackers": "",
            "TrackerConnectTimeoutSeconds": 60,
            "EncryptionMode": 0,
            "OverallDownloadLimitBytes": 0,
            "OverallUploadLimitBytes": 0,
            "PerTorrentUploadLimitBytes": 0,
            "PerTorrentDownloadLimitBytes": 0,
            "ConcurrentTorrents": 0,
            "StallTimeoutSeconds": 0,
            "SeedGoal": 0,
            "SeedRatio": 1,
            "SeedTimeMinutes": 0,
            "PrivateSeedGoal": 0,
            "PrivateSeedRatio": 1,
            "SelectedPreset": 0,
            "LineSpeedMbps": 0,
            "SpeedScheduleEnabled": false,
            "AlternateOverallDownloadLimitBytes": 0,
            "AlternateOverallUploadLimitBytes": 0,
            "SpeedScheduleStartMinutes": 540,
            "SpeedScheduleEndMinutes": 1020,
            "SpeedScheduleDays": 127,
            "SeedDetachFromQueue": true,
            "SeedCompletionAction": 0,
            "TorrentFileFolder": "",
            "MetadataCacheFolder": "",
            "MetadataUnusedDays": 90,
            "FreeSpaceReserveBytes": 1073741824,
            "ControlFileSaveIntervalSeconds": 60,
            "DiskCacheMegabytes": 16,
            "DhtRoutingTableFile": "",
            "MaxOpenFiles": 100,
            "TrackerIntervalSeconds": 0,
            "TrackerTimeoutSeconds": 60,
            "PreviewPriority": 0,
            "DisableIpv6": false,
            "WatchFolderEnabled": false,
            "WatchFolderPath": ""
          },
          "ShutdownWhenAllComplete": false,
          "UiLanguage": "",
          "AppearanceFontFamily": "Segoe UI",
          "AppearanceFontSize": 0,
          "AppearanceTheme": "dark",
          "UiMode": "all",
          "ToolbarStyle": 1,
          "ToolbarItems": [
            "resume",
            "stop",
            "clear-completed",
            "grabber",
            "import",
            "export",
            "appearance",
            "settings"
          ],
          "ConnectionProfile": "auto",
          "ProxyProfileHttp": "",
          "ProxyProfileHttps": "",
          "ProxyProfileFtp": "",
          "ProxyProfileSocks": "",
          "UseSystemProxy": false,
          "QuotaWindow": "day",
          "BytesThisHour": 0,
          "QuotaHourStamp": "",
          "CategoryDirMemory": true,
          "CategoryDirOverrides": {},
          "BrowserTargets": [],
          "UpdateFeedUrl": "",
          "CheckForUpdatesDaily": false,
          "LastUpdateCheckUtc": null,
          "GrabberProjects": []
        },
        "speed-graph.json": {
          "Version": 1,
          "MasterEnabled": true,
          "ShowSpeedGraph": false,
          "HistoryWindowSeconds": 60,
          "IsValid": true
        }
      },
      "process_stop": "taskkill_pid_tree"
    },
    "scenario-ui-observation": {
      "schema": "TASK-0.96/RAW-SCENARIO/v1",
      "scenario": "scenario-ui-observation",
      "captured_utc_range": "2026-11-22T21:44:35Z/2026-11-22T21:46:34Z",
      "source": "DeskPet FOREGROUND UIA inspection + real UIA TogglePattern clicks on the freshly built shipped Gannet.Shell.exe in --test-mode with a disposable profile; no UI state fabricated",
      "profile": "C:\\Users\\Akash\\AppData\\Local\\Temp\\Gannet-TestRuns\\08997a749d2e47da9259027c40ff57ba",
      "shipped_exe": "C:\\Users\\Akash\\AppData\\Local\\Temp\\opencode\\q96-engine-shipped\\Gannet.Shell.exe",
      "shipped_exe_sha256": "8068ae074984a202a88673c22bc1d6c480ec921761031845da120487f62fa606",
      "shipped_shell_dll_sha256": "5317e6d792df012226b337ff36d7933cfdb40f049f0596808d576865eeb36e0c",
      "shipped_core_dll_sha256": "e52dae0df74a8635da24c9631af3cd226c2971e63b793ab9e371d06cb9a40ac8",
      "cli": "--test-mode --test-profile <ui-profile> --smoke-speedgraph-report <profile>\\ui-report.json --smoke-speedgraph-sample 1048576 --smoke-speedgraph-display on",
      "app_pid": 39240,
      "main_window_hwnd": 10094596,
      "speed_graph_panel_hwnd": 21104764,
      "execution_mode": "foreground",
      "hook_report_at_observation": {
        "HOOK": "SpeedGraphSmoke/AutoSmokeSpeedGraphReport",
        "HOOK_REVISION": "TASK-0.96/F26 (test-mode-only: shipped host + row event + static edge)",
        "PROFILE_ROOT": "C:\\Users\\Akash\\AppData\\Local\\Temp\\Gannet-TestRuns\\08997a749d2e47da9259027c40ff57ba",
        "TEST_MODE_ENABLED": true,
        "SAMPLE_ARG": 1048576,
        "DISPLAY_ARG": "on",
        "INJECTED_SOURCE": "test-mode injected bytes-per-second via --smoke-speedgraph-sample, formatted into a shipped-style SpeedText string and routed through the SHIPPED SpeedGraphHost.OnSpeedTextChanged parser. The real-forwarding probe writes that value into a REAL DownloadRow's shipped SpeedText backing field and invokes the shipped OnPropertyChanged(\"SpeedText\") — VALUE ONLY is injected; the event, the MainWindow per-row forwarder, the parser/recorder, the static display edge and the WPF Polyline render are all real shipped code. The prune probe passes an explicit future timestamp to exercise the bounded window — that is a test-mode clock argument, not a polling loop.",
        "NO_POLLING_LOOP": true,
        "NO_TIMER": true,
        "NO_NEW_CHARTING_ENGINE": true,
        "NO_NEW_ENGINE_CLASS": true,
        "NO_MAINWINDOW_XAML_REWRITE": true,
        "NO_AT13_REBIND": true,
        "NO_C1_CONTRIBUTOR": true,
        "NO_GATE_ACTION": true,
        "HONEST_LIMITS_VERBATIM": "No shipped speed history buffer or chart control existed in Gannet. This feature adds ONLY an event-driven sampler on the existing DownloadRow.PropertyChanged(\"SpeedText\") event, a bounded in-memory ring buffer (HistoryWindowSeconds), and minimal rendering with built-in WPF shapes (Polyline/Canvas). It adds no new charting engine/library, no engine class, no timers, no polling loop, no MainWindow.xaml structural rewrite, and no rebind of existing AutomationIds (AT-13). The graph reflects only speed values the existing pipeline reports via SpeedText — never invented samples. Display visibility is user-initiated; default behavior is unchanged, and the graph shows only the configured bounded window of real samples.",
        "SOURCE_ANCHORS": "SettingsService.cs -> SpeedGraphHost (composition root); MainWindow.xaml.cs Rows.CollectionChanged -> per-row PropertyChanged(SpeedText) -> SpeedGraphHost.OnSpeedTextChanged -> SpeedGraphService.RecordSample/Prune; SpeedGraphPanel -> SpeedGraphHost.RequestDisplay -> SpeedGraphHost.DisplayToggleRequested -> MainWindow.OnSpeedGraphDisplayToggleRequested -> SpeedGraphPanel.SetGraphVisible; MainWindow.xaml PANEL-SPEED-GRAPH-MENU -> OnOpenSpeedGraph.",
        "HOST_WIRED": true,
        "MASTER_ENABLED": true,
        "CONFIG_VALID": true,
        "STORE_EXISTS": false,
        "PANEL_OPENED": true,
        "SAMPLE_SOURCE": "injected-sample",
        "SAMPLE_ROW_ID": "smoke:injected-row",
        "SAMPLE_SPEED_TEXT": "1.0 MB/s",
        "PARSE_OK": true,
        "PARSED_BYTES_PER_SECOND": 1048576,
        "SAMPLE_RECORD_CREATED": true,
        "SAMPLE_COUNT_BEFORE": 0,
        "SAMPLE_COUNT_AFTER": 1,
        "LAST_SAMPLE_EVENT_ID": "speedgraph:sample-bb4166f6ad4947efa8c3c2a5b39f9613",
        "LAST_SAMPLE_BUFFER_COUNT": 1,
        "PRUNE_REMOVED": 1,
        "BUFFER_COUNT_AFTER_PRUNE": 0,
        "PRUNE_COUNT_TOTAL": 1,
        "HISTORY_WINDOW_SECONDS": 60,
        "NO_SAMPLE_BUFFER_DELTA": 0,
        "DISPLAY_REQUEST_CREATED": true,
        "DISPLAY_EDGE_SUBSCRIBER_COUNT": 1,
        "LAST_DISPLAY_SOURCE": "smoke-speedgraph-hook",
        "LAST_DISPLAY_VISIBLE": true,
        "DISPLAY_IS_USER_INITIATED": true,
        "DISPLAY_REQUEST_COUNT_DELTA": 1,
        "REAL_EVENT_SOURCE_TEXT": "1.0 MB/s",
        "REAL_EVENT_SOURCE_LABEL": "INJECTED_SOURCE (value only): the speed string is written into a real DownloadRow's shipped SpeedText backing field; the PropertyChanged event, per-row forwarder, parser, recorder, static display edge and WPF Polyline render are real shipped code.",
        "REAL_EVENT_DISPATCHED": true,
        "REAL_FORWARD_HANDLER_COUNT": 1,
        "REAL_EVENT_SAMPLE_COUNT_DELTA": 1,
        "REAL_EVENT_LAST_SAMPLE_EVENT_ID": "speedgraph:sample-c0c511c87c9842f683fc1e35e37a429f",
        "POLYLINE_POINT_COUNT": 1,
        "CANVAS_VISIBILITY_AFTER_TOGGLE": "Visible",
        "SHOW_SPEED_GRAPH_PERSISTED": true,
        "JOURNAL_KIND_COUNTS": {
          "speedgraph_display_toggled": 1,
          "speedgraph_sample_processed": 2,
          "speedgraph_history_pruned": 1,
          "speedgraph_config_changed": 2,
          "speedgraph_flag_changed": 1,
          "speedgraph_recovered": 0,
          "speedgraph_invalid_store": 0
        },
        "JOURNAL_EMISSION_COUNT": 6,
        "DONE": 1
      },
      "deskpet_observations": [
        {
          "snapshot_id": "snap_331",
          "captured_utc": "2026-11-22T21:44:53.3285498+00:00",
          "target": "Speed Graph panel hwnd 21104764 (opened by the shipped OnOpenSpeedGraph path; test-mode hook)",
          "fact": "panel dialog + both shipped toggles present with their NEW AutomationIds; no existing AutomationId rebind",
          "elements": [
            {
              "name": "Speed Graph",
              "automationId": "SpeedGraphDialog",
              "type": "Window",
              "bounds": {
                "x": 600,
                "y": 290,
                "width": 720,
                "height": 500
              }
            },
            {
              "name": "Enable speed graph features",
              "automationId": "SpeedMasterToggle",
              "type": "CheckBox",
              "bounds": {
                "x": 624,
                "y": 370,
                "width": 655,
                "height": 18
              },
              "patterns": [
                "Toggle"
              ]
            },
            {
              "name": "Show speed graph",
              "automationId": "SpeedDisplayToggle",
              "type": "CheckBox",
              "bounds": {
                "x": 624,
                "y": 394,
                "width": 655,
                "height": 18
              },
              "patterns": [
                "Toggle"
              ]
            }
          ],
          "screenshot": "C:\\Users\\Akash\\AppData\\Local\\Temp\\deskpet\\shot-21104764-1795383893317.png"
        },
        {
          "snapshot_id": "snap_333",
          "captured_utc": "2026-11-22T21:45:21.5526231+00:00",
          "target": "Speed Graph panel text content (UIA deep find)",
          "fact": "status proves real event-driven render (1 sample, last 1.0 MB/s, source PropertyChanged(SpeedText), no polling); honest-limits text present verbatim",
          "elements": [
            {
              "name": "1 sample(s) in the bounded window; last 1.0 MB/s. Source: PropertyChanged(SpeedText), no polling.",
              "automationId": "SpeedGraphStatus",
              "type": "Text",
              "bounds": {
                "x": 624,
                "y": 612,
                "width": 655,
                "height": 16
              }
            },
            {
              "name": "No shipped speed history buffer or chart control existed in Gannet. This feature adds ONLY an event-driven sampler on the existing DownloadRow.PropertyChanged(\"SpeedText\") event, a bounded in-memory ring buffer (HistoryWindowSeconds), and minimal rendering with built-in WPF shapes (Polyline/Canvas). It adds no new charting engine/library, no engine class, no timers, no polling loop, no MainWindow.xaml structural rewrite, and no rebind of existing AutomationIds (AT-13). The graph reflects only speed values the existing pipeline reports via SpeedText — never invented samples. Display visibility is user-initiated; default behavior is unchanged, and the graph shows only the configured bounded window of real samples.",
              "automationId": "SpeedHonestLimits",
              "type": "Text",
              "bounds": {
                "x": 624,
                "y": 706,
                "width": 655,
                "height": 96
              }
            }
          ],
          "note": "WPF Canvas/Polyline expose no UIA control type in this tree; canvas visibility and Polyline point count read from the shipped panel via the test-mode hook (CANVAS_VISIBILITY_AFTER_TOGGLE=Visible, POLYLINE_POINT_COUNT=1), corroborated by the full-window screenshot."
        },
        {
          "snapshot_id": "snap_336",
          "captured_utc": "2026-11-22T21:45:53+00:00",
          "target": "SpeedDisplayToggle UIA TogglePattern click (foreground)",
          "fact": "real user-initiated display-off; checkbox became unchecked and canvas collapsed; journal appended display_toggled visible=false source=speed-graph-panel",
          "action": {
            "tool": "deskpet_interact",
            "action_verb": "toggle",
            "target_selector": "el_SpeedDisplayToggle_1f5809",
            "execution_mode": "foreground",
            "outcome": "moved",
            "confidence": 0.86
          },
          "screenshot": "C:\\Users\\Akash\\AppData\\Local\\Temp\\opencode\\q96-engine-harness\\panel-after-toggle.png"
        },
        {
          "snapshot_id": "snap_339",
          "captured_utc": "2026-11-22T21:46:10+00:00",
          "target": "SpeedDisplayToggle UIA TogglePattern click again (foreground)",
          "fact": "real user-initiated display-on; checkbox re-checked; journal appended display_toggled visible=true source=speed-graph-panel",
          "action": {
            "tool": "deskpet_interact",
            "action_verb": "toggle",
            "target_selector": "el_SpeedDisplayToggle_1f5809",
            "execution_mode": "foreground",
            "outcome": "unchanged",
            "confidence": 0.9,
            "note": "UIA toggle-state hash returned to the pre-off value; visual pixels changed (staleness warning recorded)"
          },
          "screenshot": "C:\\Users\\Akash\\AppData\\Local\\Temp\\opencode\\q96-engine-harness\\panel-after-reattach.png"
        },
        {
          "snapshot_id": "snap_335",
          "captured_utc": "2026-11-22T21:45:37.9582266+00:00",
          "target": "main window hwnd 10094596 toolbar AutomationIds (before graph toggles)",
          "fact": "all 12 shipped toolbar AutomationIds present and unchanged",
          "automation_ids": [
            "CustomizeToolbarButton",
            "ToolbarResumeButton",
            "ToolbarStopButton",
            "ToolbarClearCompletedButton",
            "ToolbarRefreshButton",
            "ToolbarGrabberButton",
            "ToolbarImportButton",
            "ToolbarExportButton",
            "ToolbarAppearanceButton",
            "ToolbarSettingsButton",
            "ToolbarSeedingButton",
            "ToolbarCapsButton",
            "ToolbarScrollViewer"
          ]
        },
        {
          "snapshot_id": "snap_342",
          "captured_utc": "2026-11-22T21:46:34.1486805+00:00",
          "target": "main window hwnd 10094596 toolbar AutomationIds (after graph display toggles)",
          "fact": "identical 13 UIA elements, ids and bounds to snap_335 — zero UI mutation / no AT-13 rebind while graph toggles",
          "automation_ids": [
            "CustomizeToolbarButton",
            "ToolbarResumeButton",
            "ToolbarStopButton",
            "ToolbarClearCompletedButton",
            "ToolbarRefreshButton",
            "ToolbarGrabberButton",
            "ToolbarImportButton",
            "ToolbarExportButton",
            "ToolbarAppearanceButton",
            "ToolbarSettingsButton",
            "ToolbarSeedingButton",
            "ToolbarCapsButton",
            "ToolbarScrollViewer"
          ]
        },
        {
          "snapshot_id": "snap_343",
          "captured_utc": "2026-11-22T21:47:25.9941506+00:00",
          "target": "SpeedProgressBarsNote (UIA deep find)",
          "fact": "shipped honest note present: progress bars are not replaced/restyle/rebound; no new progress-bar control",
          "elements": [
            {
              "name": "Progress bars in the download list are the shipped per-row progress indicators; this panel does not replace, restyle or rebind them. It only plots the bounded speed history the existing pipeline reports through SpeedText, using built-in WPF shapes (Polyline/Canvas) — no charting engine and no new progress-bar control.",
              "automationId": "SpeedProgressBarsNote",
              "type": "Text",
              "bounds": {
                "x": 624,
                "y": 640,
                "width": 655,
                "height": 48
              }
            }
          ]
        }
      ],
      "journal_rows_at_observation": [
        {
          "ts_utc": "2026-11-22T21:44:35.0486776+00:00",
          "torrent_id": "speedgraph:sample-bb4166f6ad4947efa8c3c2a5b39f9613",
          "evidence_json": "{\"row_id\":\"smoke:injected-row\",\"bytes_per_second\":1048576,\"source\":\"PropertyChanged(SpeedText)\",\"polling\":false,\"new_charting_engine\":false}"
        },
        {
          "ts_utc": "2026-11-22T21:44:35.0532382+00:00",
          "torrent_id": "speedgraph:all",
          "evidence_json": "{\"removed\":1,\"retained\":0,\"window_seconds\":60}"
        },
        {
          "ts_utc": "2026-11-22T21:44:35.0551286+00:00",
          "torrent_id": "speedgraph:no-sample-dde974ad74d3439b804d2ec106a37c9e",
          "evidence_json": "{\"flag\":\"default_behavior\",\"reason\":\"no-sample\"}"
        },
        {
          "ts_utc": "2026-11-22T21:44:35.0563283+00:00",
          "torrent_id": "speedgraph:display-7338d9fc7be044bab82db363ff6a1f4c",
          "evidence_json": "{\"visible\":true,\"source\":\"smoke-speedgraph-hook\",\"new_charting_engine\":false,\"mainwindow_rewrite\":false,\"no_rebind\":true}"
        },
        {
          "ts_utc": "2026-11-22T21:44:35.0726173+00:00",
          "torrent_id": "speedgraph:sample-c0c511c87c9842f683fc1e35e37a429f",
          "evidence_json": "{\"row_id\":\"smoke-speedgraph-real-row.bin\",\"bytes_per_second\":1048576,\"source\":\"PropertyChanged(SpeedText)\",\"polling\":false,\"new_charting_engine\":false}"
        },
        {
          "ts_utc": "2026-11-22T21:44:35.0736983+00:00",
          "torrent_id": "speedgraph:all",
          "evidence_json": "{\"event_kind\":\"config_set\",\"valid\":true}"
        },
        {
          "ts_utc": "2026-11-22T21:44:35.0768032+00:00",
          "torrent_id": null,
          "evidence_json": "{\"event_kind\":\"saved\",\"version\":1}"
        },
        {
          "ts_utc": "2026-11-22T21:45:45.9426936+00:00",
          "torrent_id": "speedgraph:display-f213ea82ec424387bf15f18a34ac8587",
          "evidence_json": "{\"visible\":false,\"source\":\"speed-graph-panel\",\"new_charting_engine\":false,\"mainwindow_rewrite\":false,\"no_rebind\":true}"
        },
        {
          "ts_utc": "2026-11-22T21:46:10.0070248+00:00",
          "torrent_id": "speedgraph:display-beea24f43324460a93a62f1a7f36fd85",
          "evidence_json": "{\"visible\":true,\"source\":\"speed-graph-panel\",\"new_charting_engine\":false,\"mainwindow_rewrite\":false,\"no_rebind\":true}"
        }
      ],
      "honest_limits": "DeskPet foreground UIA observed the real dialog and the real UIA-initiated toggles; the WPF Canvas/Polyline have no UIA control type in this tree, so canvas visibility and point count are taken from the shipped panel via the disclosed test-mode readback plus full-window screenshots. No UI state was fabricated. NO self-acceptance; owner acceptance pending. The disposable profile contained zero download rows, so no per-row progress-bar instances existed to inspect; AT-13 readback covers all 13 existing toolbar AutomationIds (identical before/after), and the shipped progress-bar bindings are untouched by the additive sampler.",
      "captured_utc": "2026-11-22T21:47:14Z"
    }
  }
}
```
