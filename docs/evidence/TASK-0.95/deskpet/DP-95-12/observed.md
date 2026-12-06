# DP-95-12 — observed (REAL-ENGINE)

Verbatim extract from `docs/evidence/TASK-0.95/integration/Q95-engine-proofs.json` → `dp["DP-12"]`. Generated from the shipped app's own smoke report, profile journal/settings and DeskPet foreground UIA inspection. No interpretation added here. NO self-acceptance; owner acceptance pending.

```json
{
  "tier": "REAL-ENGINE",
  "composition": "shipped",
  "composition_qualifier": "shipped",
  "captured_utc": "2026-11-22T20:46:25Z",
  "claim": "DP-12 no new polling loop: event tracing / smoke readback shows 0 background Timer/DispatcherTimer; journal counts match dispatched events exactly; stress S1 background_polling=0.",
  "verdict": "PASS",
  "reason": "MEASURED + READBACK: in every fresh profile the journal counts are exactly toolbar.size_adapted=2, toolbar.dpi_adapted=1, toolbar.density_changed=1 and 0 for the other four toolbar kinds, matching SIZE_COUNT_DELTA_TOTAL=2, DPI_COUNT_DELTA=1 and DENSITY_REQUEST_COUNT_DELTA=1 with zero surplus rows. journal_unchanged_across_idle=true for all three scenarios (3 s idle after process stop, no events delivered). Source scan for DispatcherTimer/Timer/System.Timers/Task.Delay/while(true) in all four Core ToolbarResponsive files and in ToolbarResponsiveSmoke.cs returned NO matches. Existing stress S1 artifact records 200/200 size/DPI events, 200/200 journal rows and background_polling=0 (cited as context, not re-measured here).",
  "measured": {
    "source_timer_scan": {
      "paths": [
        "src/Gannet.Core/ToolbarResponsive/ToolbarStore.cs",
        "src/Gannet.Core/ToolbarResponsive/ToolbarResponsiveService.cs",
        "src/Gannet.Core/ToolbarResponsive/ToolbarResponsiveModel.cs",
        "src/Gannet.Core/ToolbarResponsive/ToolbarDoctor.cs",
        "src/Gannet.Shell/ToolbarResponsiveSmoke.cs"
      ],
      "pattern": "DispatcherTimer|\\bTimer\\b|System\\.Timers|Task\\.Delay|while\\s*\\(true\\)",
      "matches": [],
      "result": "NO_MATCHES"
    },
    "existing_stress_artifact_cited_not_remeasured": {
      "schema": "TASK-0.95/STRESS-S1/v1",
      "scenario": "200 WPF SizeChanged + 200 DpiChanged events (event-driven, no polling)",
      "size_events": 200,
      "dpi_events": 200,
      "size_count": 200,
      "dpi_count": 200,
      "journal_size": 200,
      "journal_dpi": 200,
      "background_polling": 0,
      "result": "PASS"
    },
    "scenario-full-width": {
      "scenario": "scenario-full-width",
      "captured_utc": "2026-11-22T20:46:25Z",
      "ended_utc": "2026-11-22T20:46:28Z",
      "profile": "C:\\Users\\Akash\\AppData\\Local\\Temp\\Gannet-TestRuns\\09d66a2c89da448b940e76b9c4b5505b",
      "shipped_exe": "C:\\Users\\Akash\\AppData\\Local\\Temp\\opencode\\q95-engine-shipped\\Gannet.Shell.exe",
      "shipped_exe_sha256": "8068ae074984a202a88673c22bc1d6c480ec921761031845da120487f62fa606",
      "shipped_shell_dll_sha256": "06ab3698cc318ca1ff80e5e4d9c702c5dc2172a98fc660b55fc9b9abfa06e536",
      "shipped_core_dll_sha256": "fd7462d06175a68ecd86e0f75104414c1b0e898a04a9ecdbdbd87997e4addf50",
      "cli": "--test-mode --test-profile C:\\Users\\Akash\\AppData\\Local\\Temp\\Gannet-TestRuns\\09d66a2c89da448b940e76b9c4b5505b --smoke-toolbar-report C:\\Users\\Akash\\AppData\\Local\\Temp\\Gannet-TestRuns\\09d66a2c89da448b940e76b9c4b5505b\\scenario-full-width-report.json --smoke-toolbar-width 1400 --smoke-toolbar-density normal",
      "app_pid": 29852,
      "report_path": "C:\\Users\\Akash\\AppData\\Local\\Temp\\Gannet-TestRuns\\09d66a2c89da448b940e76b9c4b5505b\\scenario-full-width-report.json",
      "hook_report": {
        "HOOK": "ToolbarResponsiveSmoke/AutoSmokeToolbarReport",
        "HOOK_REVISION": "TASK-0.95/F17 (test-mode-only: shipped composition root + WPF events + density edge)",
        "PROFILE_ROOT": "C:\\Users\\Akash\\AppData\\Local\\Temp\\Gannet-TestRuns\\09d66a2c89da448b940e76b9c4b5505b",
        "TEST_MODE_ENABLED": true,
        "WIDTH_ARG": 1400,
        "DENSITY_ARG": "normal",
        "INJECTED_SOURCE": "test-mode injected width via --smoke-toolbar-width applied through the EXISTING UpdateHeaderResponsiveLayout, and reflection-constructed SizeChanged/DpiChanged args raised through the SHIPPED WPF subscriptions; density via --smoke-toolbar-density on the shipped static edge. The subscriptions, the existing adaptation path, the host/service/store/journal and the MainWindow density state path are real — no new layout engine, no polling loop, no MainWindow rewrite, no AutomationId rebind.",
        "NO_POLLING_LOOP": true,
        "NO_NEW_LAYOUT_ENGINE": true,
        "NO_MAINWINDOW_REWRITE": true,
        "NO_NEW_THEME_ENGINE": true,
        "NO_AT13_REBIND": true,
        "NO_C1_CONTRIBUTOR": true,
        "NO_GATE_ACTION": true,
        "HONEST_LIMITS_VERBATIM": "Size-based responsive toolbar density is ALREADY SHIPPED: MainWindow handles SizeChanged → ToolbarDensityTier (Full/Compact/IconOnly) → ApplyToolbar. This feature adds ONLY a DpiChanged WPF event subscription that calls that existing adaptation path, a user-initiated density affordance reusing the existing toggle/store, and honest evidence. No new layout engine, no rewrite of MainWindow.xaml, no new theme engine, no continuous polling loop, and no rebind of existing AutomationIds (AT-13). Density changes are user-initiated, never automatically inferred. Layout adaptation is strictly event-driven (SizeChanged/DpiChanged) and bounded to the existing toolbar capacity — core icons are preserved.",
        "SOURCE_ANCHORS": "MainWindow.xaml.cs: constructor SizeChanged += OnWindowSizeChanged / DpiChanged += OnWindowDpiChanged; OnWindowSizeChanged -> RecordSizeChanged + UpdateHeaderResponsiveLayout; OnWindowDpiChanged -> RecordDpiChanged + UpdateHeaderResponsiveLayout; UpdateHeaderResponsiveLayout -> ToolbarDensityTier -> ApplyToolbar (SHIPPED, unchanged); OnToolbarDensityChangeRequested -> existing OnToggleCompactDensity state path; ToolbarResponsiveHost.cs static DensityChangeRequested edge; SettingsService.cs composition root.",
        "COMPACT_DENSITY_AT_ENTRY": false,
        "HOST_WIRED": true,
        "MASTER_ENABLED": true,
        "CONFIG_VALID": true,
        "STORE_EXISTS": false,
        "SIZE_EVENT_FIRED": true,
        "SIZE_COUNT_DELTA_FROM_EVENT": 1,
        "SIZE_SUBSCRIBER_COUNT": 1,
        "LAYOUT_TIER_AT_INJECTED_WIDTH": "Full",
        "STATUS_FILTER_PILL_VISIBILITY": "Visible",
        "STATUS_COMPACT_BUTTON_VISIBILITY": "Collapsed",
        "INJECTED_WIDTH_APPLIED": 1400,
        "SIZE_COUNT_DELTA_TOTAL": 2,
        "DPI_SUBSCRIBER_COUNT": 1,
        "DPI_EVENT_FIRED": true,
        "DPI_COUNT_DELTA": 1,
        "LAST_ADAPTATION_TRIGGER": "dpi",
        "LAST_ADAPTATION_STATUS": "adapted",
        "DENSITY_REQUEST_CREATED": true,
        "DENSITY_EDGE_SUBSCRIBER_COUNT": 1,
        "LAST_DENSITY_REQUEST_DENSITY": "Normal",
        "LAST_DENSITY_SOURCE": "smoke-toolbar-hook",
        "DENSITY_IS_USER_INITIATED": true,
        "DENSITY_REQUEST_COUNT_DELTA": 1,
        "COMPACT_DENSITY_BEFORE": false,
        "COMPACT_DENSITY_READBACK": false,
        "COMPACT_MENU_ITEM_CHECKED": false,
        "DENSITY_STATE_APPLIED": true,
        "JOURNAL_KIND_COUNTS": {
          "toolbar_density_changed": 1,
          "toolbar_size_adapted": 2,
          "toolbar_dpi_adapted": 1,
          "toolbar_config_changed": 0,
          "toolbar_flag_changed": 0,
          "toolbar_recovered": 0,
          "toolbar_invalid_store": 0
        },
        "JOURNAL_EMISSION_COUNT": 4,
        "DONE": 1
      },
      "journal_at_report": {
        "_files": [
          "C:\\Users\\Akash\\AppData\\Local\\Temp\\Gannet-TestRuns\\09d66a2c89da448b940e76b9c4b5505b\\journal\\observer-journal.db",
          "C:\\Users\\Akash\\AppData\\Local\\Temp\\Gannet-TestRuns\\09d66a2c89da448b940e76b9c4b5505b\\journal\\observer-journal.db-shm",
          "C:\\Users\\Akash\\AppData\\Local\\Temp\\Gannet-TestRuns\\09d66a2c89da448b940e76b9c4b5505b\\journal\\observer-journal.db-wal"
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
          "resolver.capability": 1,
          "toolbar.density_changed": 1,
          "toolbar.dpi_adapted": 1,
          "toolbar.size_adapted": 2
        },
        "observer-journal.db_rows": {
          "toolbar": [
            {
              "ts_utc": "2026-11-22T20:46:27.1443167+00:00",
              "torrent_id": "toolbar:size-4bfa3acc817a4b41b9f8bec4684a83d0",
              "actor": "user",
              "evidence_json": "{\"trigger\":\"size\",\"width\":1280,\"new_layout_engine\":false,\"polling_loop\":false,\"existing_path\":\"UpdateHeaderResponsiveLayout/ApplyToolbar\"}"
            },
            {
              "ts_utc": "2026-11-22T20:46:27.1466259+00:00",
              "torrent_id": "toolbar:size-43f66d9ab4da43889ffb89057da8c9fd",
              "actor": "user",
              "evidence_json": "{\"trigger\":\"size\",\"width\":1400,\"new_layout_engine\":false,\"polling_loop\":false,\"existing_path\":\"UpdateHeaderResponsiveLayout/ApplyToolbar\"}"
            },
            {
              "ts_utc": "2026-11-22T20:46:27.1474568+00:00",
              "torrent_id": "toolbar:dpi-63d85888df9442d9a36a96d58f2d4fb4",
              "actor": "user",
              "evidence_json": "{\"trigger\":\"dpi\",\"width\":1280,\"new_layout_engine\":false,\"polling_loop\":false,\"existing_path\":\"UpdateHeaderResponsiveLayout/ApplyToolbar\"}"
            },
            {
              "ts_utc": "2026-11-22T20:46:27.1481834+00:00",
              "torrent_id": "toolbar:density-212bf28154184a1eac03bd7c896db6aa",
              "actor": "user",
              "evidence_json": "{\"density\":\"Normal\",\"source\":\"smoke-toolbar-hook\",\"new_layout_engine\":false,\"mainwindow_rewrite\":false,\"no_rebind\":true}"
            }
          ]
        }
      },
      "journal_after_3s_idle": {
        "_files": [
          "C:\\Users\\Akash\\AppData\\Local\\Temp\\Gannet-TestRuns\\09d66a2c89da448b940e76b9c4b5505b\\journal\\observer-journal.db",
          "C:\\Users\\Akash\\AppData\\Local\\Temp\\Gannet-TestRuns\\09d66a2c89da448b940e76b9c4b5505b\\journal\\observer-journal.db-shm",
          "C:\\Users\\Akash\\AppData\\Local\\Temp\\Gannet-TestRuns\\09d66a2c89da448b940e76b9c4b5505b\\journal\\observer-journal.db-wal"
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
          "resolver.capability": 1,
          "toolbar.density_changed": 1,
          "toolbar.dpi_adapted": 1,
          "toolbar.size_adapted": 2
        },
        "observer-journal.db_rows": {
          "toolbar": [
            {
              "ts_utc": "2026-11-22T20:46:27.1443167+00:00",
              "torrent_id": "toolbar:size-4bfa3acc817a4b41b9f8bec4684a83d0",
              "actor": "user",
              "evidence_json": "{\"trigger\":\"size\",\"width\":1280,\"new_layout_engine\":false,\"polling_loop\":false,\"existing_path\":\"UpdateHeaderResponsiveLayout/ApplyToolbar\"}"
            },
            {
              "ts_utc": "2026-11-22T20:46:27.1466259+00:00",
              "torrent_id": "toolbar:size-43f66d9ab4da43889ffb89057da8c9fd",
              "actor": "user",
              "evidence_json": "{\"trigger\":\"size\",\"width\":1400,\"new_layout_engine\":false,\"polling_loop\":false,\"existing_path\":\"UpdateHeaderResponsiveLayout/ApplyToolbar\"}"
            },
            {
              "ts_utc": "2026-11-22T20:46:27.1474568+00:00",
              "torrent_id": "toolbar:dpi-63d85888df9442d9a36a96d58f2d4fb4",
              "actor": "user",
              "evidence_json": "{\"trigger\":\"dpi\",\"width\":1280,\"new_layout_engine\":false,\"polling_loop\":false,\"existing_path\":\"UpdateHeaderResponsiveLayout/ApplyToolbar\"}"
            },
            {
              "ts_utc": "2026-11-22T20:46:27.1481834+00:00",
              "torrent_id": "toolbar:density-212bf28154184a1eac03bd7c896db6aa",
              "actor": "user",
              "evidence_json": "{\"density\":\"Normal\",\"source\":\"smoke-toolbar-hook\",\"new_layout_engine\":false,\"mainwindow_rewrite\":false,\"no_rebind\":true}"
            }
          ]
        }
      },
      "journal_unchanged_across_idle": true,
      "persisted_profile_snapshot": {
        "settings.json": {
          "DefaultConnections": 8,
          "MaxConcurrentDownloads": 3,
          "DefaultDirectory": "C:\\Users\\Akash\\AppData\\Local\\Temp\\Gannet-TestRuns\\09d66a2c89da448b940e76b9c4b5505b\\downloads",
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
        }
      },
      "process_stop": "taskkill_pid_tree",
      "proc_returncode_at_capture": 1,
      "stdout_tail": "",
      "stderr_tail": ""
    },
    "scenario-icon-only": {
      "scenario": "scenario-icon-only",
      "captured_utc": "2026-11-22T20:46:31Z",
      "ended_utc": "2026-11-22T20:46:34Z",
      "profile": "C:\\Users\\Akash\\AppData\\Local\\Temp\\Gannet-TestRuns\\d70067f0baea4706b509c878de7afa31",
      "shipped_exe": "C:\\Users\\Akash\\AppData\\Local\\Temp\\opencode\\q95-engine-shipped\\Gannet.Shell.exe",
      "shipped_exe_sha256": "8068ae074984a202a88673c22bc1d6c480ec921761031845da120487f62fa606",
      "shipped_shell_dll_sha256": "06ab3698cc318ca1ff80e5e4d9c702c5dc2172a98fc660b55fc9b9abfa06e536",
      "shipped_core_dll_sha256": "fd7462d06175a68ecd86e0f75104414c1b0e898a04a9ecdbdbd87997e4addf50",
      "cli": "--test-mode --test-profile C:\\Users\\Akash\\AppData\\Local\\Temp\\Gannet-TestRuns\\d70067f0baea4706b509c878de7afa31 --smoke-toolbar-report C:\\Users\\Akash\\AppData\\Local\\Temp\\Gannet-TestRuns\\d70067f0baea4706b509c878de7afa31\\scenario-icon-only-report.json --smoke-toolbar-width 900 --smoke-toolbar-density compact",
      "app_pid": 49972,
      "report_path": "C:\\Users\\Akash\\AppData\\Local\\Temp\\Gannet-TestRuns\\d70067f0baea4706b509c878de7afa31\\scenario-icon-only-report.json",
      "hook_report": {
        "HOOK": "ToolbarResponsiveSmoke/AutoSmokeToolbarReport",
        "HOOK_REVISION": "TASK-0.95/F17 (test-mode-only: shipped composition root + WPF events + density edge)",
        "PROFILE_ROOT": "C:\\Users\\Akash\\AppData\\Local\\Temp\\Gannet-TestRuns\\d70067f0baea4706b509c878de7afa31",
        "TEST_MODE_ENABLED": true,
        "WIDTH_ARG": 900,
        "DENSITY_ARG": "compact",
        "INJECTED_SOURCE": "test-mode injected width via --smoke-toolbar-width applied through the EXISTING UpdateHeaderResponsiveLayout, and reflection-constructed SizeChanged/DpiChanged args raised through the SHIPPED WPF subscriptions; density via --smoke-toolbar-density on the shipped static edge. The subscriptions, the existing adaptation path, the host/service/store/journal and the MainWindow density state path are real — no new layout engine, no polling loop, no MainWindow rewrite, no AutomationId rebind.",
        "NO_POLLING_LOOP": true,
        "NO_NEW_LAYOUT_ENGINE": true,
        "NO_MAINWINDOW_REWRITE": true,
        "NO_NEW_THEME_ENGINE": true,
        "NO_AT13_REBIND": true,
        "NO_C1_CONTRIBUTOR": true,
        "NO_GATE_ACTION": true,
        "HONEST_LIMITS_VERBATIM": "Size-based responsive toolbar density is ALREADY SHIPPED: MainWindow handles SizeChanged → ToolbarDensityTier (Full/Compact/IconOnly) → ApplyToolbar. This feature adds ONLY a DpiChanged WPF event subscription that calls that existing adaptation path, a user-initiated density affordance reusing the existing toggle/store, and honest evidence. No new layout engine, no rewrite of MainWindow.xaml, no new theme engine, no continuous polling loop, and no rebind of existing AutomationIds (AT-13). Density changes are user-initiated, never automatically inferred. Layout adaptation is strictly event-driven (SizeChanged/DpiChanged) and bounded to the existing toolbar capacity — core icons are preserved.",
        "SOURCE_ANCHORS": "MainWindow.xaml.cs: constructor SizeChanged += OnWindowSizeChanged / DpiChanged += OnWindowDpiChanged; OnWindowSizeChanged -> RecordSizeChanged + UpdateHeaderResponsiveLayout; OnWindowDpiChanged -> RecordDpiChanged + UpdateHeaderResponsiveLayout; UpdateHeaderResponsiveLayout -> ToolbarDensityTier -> ApplyToolbar (SHIPPED, unchanged); OnToolbarDensityChangeRequested -> existing OnToggleCompactDensity state path; ToolbarResponsiveHost.cs static DensityChangeRequested edge; SettingsService.cs composition root.",
        "COMPACT_DENSITY_AT_ENTRY": false,
        "HOST_WIRED": true,
        "MASTER_ENABLED": true,
        "CONFIG_VALID": true,
        "STORE_EXISTS": false,
        "SIZE_EVENT_FIRED": true,
        "SIZE_COUNT_DELTA_FROM_EVENT": 1,
        "SIZE_SUBSCRIBER_COUNT": 1,
        "LAYOUT_TIER_AT_INJECTED_WIDTH": "IconOnly",
        "STATUS_FILTER_PILL_VISIBILITY": "Collapsed",
        "STATUS_COMPACT_BUTTON_VISIBILITY": "Visible",
        "INJECTED_WIDTH_APPLIED": 900,
        "SIZE_COUNT_DELTA_TOTAL": 2,
        "DPI_SUBSCRIBER_COUNT": 1,
        "DPI_EVENT_FIRED": true,
        "DPI_COUNT_DELTA": 1,
        "LAST_ADAPTATION_TRIGGER": "dpi",
        "LAST_ADAPTATION_STATUS": "adapted",
        "DENSITY_REQUEST_CREATED": true,
        "DENSITY_EDGE_SUBSCRIBER_COUNT": 1,
        "LAST_DENSITY_REQUEST_DENSITY": "Compact",
        "LAST_DENSITY_SOURCE": "smoke-toolbar-hook",
        "DENSITY_IS_USER_INITIATED": true,
        "DENSITY_REQUEST_COUNT_DELTA": 1,
        "COMPACT_DENSITY_BEFORE": false,
        "COMPACT_DENSITY_READBACK": true,
        "COMPACT_MENU_ITEM_CHECKED": true,
        "DENSITY_STATE_APPLIED": true,
        "JOURNAL_KIND_COUNTS": {
          "toolbar_density_changed": 1,
          "toolbar_size_adapted": 2,
          "toolbar_dpi_adapted": 1,
          "toolbar_config_changed": 0,
          "toolbar_flag_changed": 0,
          "toolbar_recovered": 0,
          "toolbar_invalid_store": 0
        },
        "JOURNAL_EMISSION_COUNT": 4,
        "DONE": 1
      },
      "journal_at_report": {
        "_files": [
          "C:\\Users\\Akash\\AppData\\Local\\Temp\\Gannet-TestRuns\\d70067f0baea4706b509c878de7afa31\\journal\\observer-journal.db",
          "C:\\Users\\Akash\\AppData\\Local\\Temp\\Gannet-TestRuns\\d70067f0baea4706b509c878de7afa31\\journal\\observer-journal.db-shm",
          "C:\\Users\\Akash\\AppData\\Local\\Temp\\Gannet-TestRuns\\d70067f0baea4706b509c878de7afa31\\journal\\observer-journal.db-wal"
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
          "resolver.capability": 1,
          "toolbar.density_changed": 1,
          "toolbar.dpi_adapted": 1,
          "toolbar.size_adapted": 2
        },
        "observer-journal.db_rows": {
          "toolbar": [
            {
              "ts_utc": "2026-11-22T20:46:32.8745818+00:00",
              "torrent_id": "toolbar:size-28038d0a40da48de8200d7b31a393e30",
              "actor": "user",
              "evidence_json": "{\"trigger\":\"size\",\"width\":1280,\"new_layout_engine\":false,\"polling_loop\":false,\"existing_path\":\"UpdateHeaderResponsiveLayout/ApplyToolbar\"}"
            },
            {
              "ts_utc": "2026-11-22T20:46:32.8767857+00:00",
              "torrent_id": "toolbar:size-23df2ba5b2354275abb20472ac4721ae",
              "actor": "user",
              "evidence_json": "{\"trigger\":\"size\",\"width\":900,\"new_layout_engine\":false,\"polling_loop\":false,\"existing_path\":\"UpdateHeaderResponsiveLayout/ApplyToolbar\"}"
            },
            {
              "ts_utc": "2026-11-22T20:46:32.8775111+00:00",
              "torrent_id": "toolbar:dpi-6d5f0ec5aa8a40fab2459d08214df09a",
              "actor": "user",
              "evidence_json": "{\"trigger\":\"dpi\",\"width\":1280,\"new_layout_engine\":false,\"polling_loop\":false,\"existing_path\":\"UpdateHeaderResponsiveLayout/ApplyToolbar\"}"
            },
            {
              "ts_utc": "2026-11-22T20:46:32.8782350+00:00",
              "torrent_id": "toolbar:density-30a851c76773460992bbcd8a129532af",
              "actor": "user",
              "evidence_json": "{\"density\":\"Compact\",\"source\":\"smoke-toolbar-hook\",\"new_layout_engine\":false,\"mainwindow_rewrite\":false,\"no_rebind\":true}"
            }
          ]
        }
      },
      "journal_after_3s_idle": {
        "_files": [
          "C:\\Users\\Akash\\AppData\\Local\\Temp\\Gannet-TestRuns\\d70067f0baea4706b509c878de7afa31\\journal\\observer-journal.db",
          "C:\\Users\\Akash\\AppData\\Local\\Temp\\Gannet-TestRuns\\d70067f0baea4706b509c878de7afa31\\journal\\observer-journal.db-shm",
          "C:\\Users\\Akash\\AppData\\Local\\Temp\\Gannet-TestRuns\\d70067f0baea4706b509c878de7afa31\\journal\\observer-journal.db-wal"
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
          "resolver.capability": 1,
          "toolbar.density_changed": 1,
          "toolbar.dpi_adapted": 1,
          "toolbar.size_adapted": 2
        },
        "observer-journal.db_rows": {
          "toolbar": [
            {
              "ts_utc": "2026-11-22T20:46:32.8745818+00:00",
              "torrent_id": "toolbar:size-28038d0a40da48de8200d7b31a393e30",
              "actor": "user",
              "evidence_json": "{\"trigger\":\"size\",\"width\":1280,\"new_layout_engine\":false,\"polling_loop\":false,\"existing_path\":\"UpdateHeaderResponsiveLayout/ApplyToolbar\"}"
            },
            {
              "ts_utc": "2026-11-22T20:46:32.8767857+00:00",
              "torrent_id": "toolbar:size-23df2ba5b2354275abb20472ac4721ae",
              "actor": "user",
              "evidence_json": "{\"trigger\":\"size\",\"width\":900,\"new_layout_engine\":false,\"polling_loop\":false,\"existing_path\":\"UpdateHeaderResponsiveLayout/ApplyToolbar\"}"
            },
            {
              "ts_utc": "2026-11-22T20:46:32.8775111+00:00",
              "torrent_id": "toolbar:dpi-6d5f0ec5aa8a40fab2459d08214df09a",
              "actor": "user",
              "evidence_json": "{\"trigger\":\"dpi\",\"width\":1280,\"new_layout_engine\":false,\"polling_loop\":false,\"existing_path\":\"UpdateHeaderResponsiveLayout/ApplyToolbar\"}"
            },
            {
              "ts_utc": "2026-11-22T20:46:32.8782350+00:00",
              "torrent_id": "toolbar:density-30a851c76773460992bbcd8a129532af",
              "actor": "user",
              "evidence_json": "{\"density\":\"Compact\",\"source\":\"smoke-toolbar-hook\",\"new_layout_engine\":false,\"mainwindow_rewrite\":false,\"no_rebind\":true}"
            }
          ]
        }
      },
      "journal_unchanged_across_idle": true,
      "persisted_profile_snapshot": {
        "settings.json": {
          "DefaultConnections": 8,
          "MaxConcurrentDownloads": 3,
          "DefaultDirectory": "C:\\Users\\Akash\\AppData\\Local\\Temp\\Gannet-TestRuns\\d70067f0baea4706b509c878de7afa31\\downloads",
          "ForceCaptureKey": "ctrl",
          "PreventCaptureKey": "alt",
          "TempDirectory": "",
          "FirstRunDone": true,
          "ShowTipsOnStartup": true,
          "NextTipIndex": 0,
          "AutoStartWithWindows": false,
          "ClipboardMonitoring": true,
          "CompactRowDensity": true,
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
        }
      },
      "process_stop": "taskkill_pid_tree",
      "proc_returncode_at_capture": 1,
      "stdout_tail": "",
      "stderr_tail": ""
    },
    "scenario-mid-tier": {
      "scenario": "scenario-mid-tier",
      "captured_utc": "2026-11-22T20:46:37Z",
      "ended_utc": "2026-11-22T20:46:39Z",
      "profile": "C:\\Users\\Akash\\AppData\\Local\\Temp\\Gannet-TestRuns\\f2e6d1d07f1d48eeaeb59114a7cf4938",
      "shipped_exe": "C:\\Users\\Akash\\AppData\\Local\\Temp\\opencode\\q95-engine-shipped\\Gannet.Shell.exe",
      "shipped_exe_sha256": "8068ae074984a202a88673c22bc1d6c480ec921761031845da120487f62fa606",
      "shipped_shell_dll_sha256": "06ab3698cc318ca1ff80e5e4d9c702c5dc2172a98fc660b55fc9b9abfa06e536",
      "shipped_core_dll_sha256": "fd7462d06175a68ecd86e0f75104414c1b0e898a04a9ecdbdbd87997e4addf50",
      "cli": "--test-mode --test-profile C:\\Users\\Akash\\AppData\\Local\\Temp\\Gannet-TestRuns\\f2e6d1d07f1d48eeaeb59114a7cf4938 --smoke-toolbar-report C:\\Users\\Akash\\AppData\\Local\\Temp\\Gannet-TestRuns\\f2e6d1d07f1d48eeaeb59114a7cf4938\\scenario-mid-tier-report.json --smoke-toolbar-width 1100 --smoke-toolbar-density normal",
      "app_pid": 34240,
      "report_path": "C:\\Users\\Akash\\AppData\\Local\\Temp\\Gannet-TestRuns\\f2e6d1d07f1d48eeaeb59114a7cf4938\\scenario-mid-tier-report.json",
      "hook_report": {
        "HOOK": "ToolbarResponsiveSmoke/AutoSmokeToolbarReport",
        "HOOK_REVISION": "TASK-0.95/F17 (test-mode-only: shipped composition root + WPF events + density edge)",
        "PROFILE_ROOT": "C:\\Users\\Akash\\AppData\\Local\\Temp\\Gannet-TestRuns\\f2e6d1d07f1d48eeaeb59114a7cf4938",
        "TEST_MODE_ENABLED": true,
        "WIDTH_ARG": 1100,
        "DENSITY_ARG": "normal",
        "INJECTED_SOURCE": "test-mode injected width via --smoke-toolbar-width applied through the EXISTING UpdateHeaderResponsiveLayout, and reflection-constructed SizeChanged/DpiChanged args raised through the SHIPPED WPF subscriptions; density via --smoke-toolbar-density on the shipped static edge. The subscriptions, the existing adaptation path, the host/service/store/journal and the MainWindow density state path are real — no new layout engine, no polling loop, no MainWindow rewrite, no AutomationId rebind.",
        "NO_POLLING_LOOP": true,
        "NO_NEW_LAYOUT_ENGINE": true,
        "NO_MAINWINDOW_REWRITE": true,
        "NO_NEW_THEME_ENGINE": true,
        "NO_AT13_REBIND": true,
        "NO_C1_CONTRIBUTOR": true,
        "NO_GATE_ACTION": true,
        "HONEST_LIMITS_VERBATIM": "Size-based responsive toolbar density is ALREADY SHIPPED: MainWindow handles SizeChanged → ToolbarDensityTier (Full/Compact/IconOnly) → ApplyToolbar. This feature adds ONLY a DpiChanged WPF event subscription that calls that existing adaptation path, a user-initiated density affordance reusing the existing toggle/store, and honest evidence. No new layout engine, no rewrite of MainWindow.xaml, no new theme engine, no continuous polling loop, and no rebind of existing AutomationIds (AT-13). Density changes are user-initiated, never automatically inferred. Layout adaptation is strictly event-driven (SizeChanged/DpiChanged) and bounded to the existing toolbar capacity — core icons are preserved.",
        "SOURCE_ANCHORS": "MainWindow.xaml.cs: constructor SizeChanged += OnWindowSizeChanged / DpiChanged += OnWindowDpiChanged; OnWindowSizeChanged -> RecordSizeChanged + UpdateHeaderResponsiveLayout; OnWindowDpiChanged -> RecordDpiChanged + UpdateHeaderResponsiveLayout; UpdateHeaderResponsiveLayout -> ToolbarDensityTier -> ApplyToolbar (SHIPPED, unchanged); OnToolbarDensityChangeRequested -> existing OnToggleCompactDensity state path; ToolbarResponsiveHost.cs static DensityChangeRequested edge; SettingsService.cs composition root.",
        "COMPACT_DENSITY_AT_ENTRY": false,
        "HOST_WIRED": true,
        "MASTER_ENABLED": true,
        "CONFIG_VALID": true,
        "STORE_EXISTS": false,
        "SIZE_EVENT_FIRED": true,
        "SIZE_COUNT_DELTA_FROM_EVENT": 1,
        "SIZE_SUBSCRIBER_COUNT": 1,
        "LAYOUT_TIER_AT_INJECTED_WIDTH": "Compact",
        "STATUS_FILTER_PILL_VISIBILITY": "Collapsed",
        "STATUS_COMPACT_BUTTON_VISIBILITY": "Visible",
        "INJECTED_WIDTH_APPLIED": 1100,
        "SIZE_COUNT_DELTA_TOTAL": 2,
        "DPI_SUBSCRIBER_COUNT": 1,
        "DPI_EVENT_FIRED": true,
        "DPI_COUNT_DELTA": 1,
        "LAST_ADAPTATION_TRIGGER": "dpi",
        "LAST_ADAPTATION_STATUS": "adapted",
        "DENSITY_REQUEST_CREATED": true,
        "DENSITY_EDGE_SUBSCRIBER_COUNT": 1,
        "LAST_DENSITY_REQUEST_DENSITY": "Normal",
        "LAST_DENSITY_SOURCE": "smoke-toolbar-hook",
        "DENSITY_IS_USER_INITIATED": true,
        "DENSITY_REQUEST_COUNT_DELTA": 1,
        "COMPACT_DENSITY_BEFORE": false,
        "COMPACT_DENSITY_READBACK": false,
        "COMPACT_MENU_ITEM_CHECKED": false,
        "DENSITY_STATE_APPLIED": true,
        "JOURNAL_KIND_COUNTS": {
          "toolbar_density_changed": 1,
          "toolbar_size_adapted": 2,
          "toolbar_dpi_adapted": 1,
          "toolbar_config_changed": 0,
          "toolbar_flag_changed": 0,
          "toolbar_recovered": 0,
          "toolbar_invalid_store": 0
        },
        "JOURNAL_EMISSION_COUNT": 4,
        "DONE": 1
      },
      "journal_at_report": {
        "_files": [
          "C:\\Users\\Akash\\AppData\\Local\\Temp\\Gannet-TestRuns\\f2e6d1d07f1d48eeaeb59114a7cf4938\\journal\\observer-journal.db",
          "C:\\Users\\Akash\\AppData\\Local\\Temp\\Gannet-TestRuns\\f2e6d1d07f1d48eeaeb59114a7cf4938\\journal\\observer-journal.db-shm",
          "C:\\Users\\Akash\\AppData\\Local\\Temp\\Gannet-TestRuns\\f2e6d1d07f1d48eeaeb59114a7cf4938\\journal\\observer-journal.db-wal"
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
          "resolver.capability": 1,
          "toolbar.density_changed": 1,
          "toolbar.dpi_adapted": 1,
          "toolbar.size_adapted": 2
        },
        "observer-journal.db_rows": {
          "toolbar": [
            {
              "ts_utc": "2026-11-22T20:46:38.5764344+00:00",
              "torrent_id": "toolbar:size-5f8b2620df3443bb80709e4e859a22bc",
              "actor": "user",
              "evidence_json": "{\"trigger\":\"size\",\"width\":1280,\"new_layout_engine\":false,\"polling_loop\":false,\"existing_path\":\"UpdateHeaderResponsiveLayout/ApplyToolbar\"}"
            },
            {
              "ts_utc": "2026-11-22T20:46:38.5790187+00:00",
              "torrent_id": "toolbar:size-9a7ea042c4aa4153a55e53fe75c0a4b2",
              "actor": "user",
              "evidence_json": "{\"trigger\":\"size\",\"width\":1100,\"new_layout_engine\":false,\"polling_loop\":false,\"existing_path\":\"UpdateHeaderResponsiveLayout/ApplyToolbar\"}"
            },
            {
              "ts_utc": "2026-11-22T20:46:38.5799774+00:00",
              "torrent_id": "toolbar:dpi-b4a2759e244f4d169e81e26bdb2f62bf",
              "actor": "user",
              "evidence_json": "{\"trigger\":\"dpi\",\"width\":1280,\"new_layout_engine\":false,\"polling_loop\":false,\"existing_path\":\"UpdateHeaderResponsiveLayout/ApplyToolbar\"}"
            },
            {
              "ts_utc": "2026-11-22T20:46:38.5808884+00:00",
              "torrent_id": "toolbar:density-db0c732571a748c2bd80d5c2b0801a37",
              "actor": "user",
              "evidence_json": "{\"density\":\"Normal\",\"source\":\"smoke-toolbar-hook\",\"new_layout_engine\":false,\"mainwindow_rewrite\":false,\"no_rebind\":true}"
            }
          ]
        }
      },
      "journal_after_3s_idle": {
        "_files": [
          "C:\\Users\\Akash\\AppData\\Local\\Temp\\Gannet-TestRuns\\f2e6d1d07f1d48eeaeb59114a7cf4938\\journal\\observer-journal.db",
          "C:\\Users\\Akash\\AppData\\Local\\Temp\\Gannet-TestRuns\\f2e6d1d07f1d48eeaeb59114a7cf4938\\journal\\observer-journal.db-shm",
          "C:\\Users\\Akash\\AppData\\Local\\Temp\\Gannet-TestRuns\\f2e6d1d07f1d48eeaeb59114a7cf4938\\journal\\observer-journal.db-wal"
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
          "resolver.capability": 1,
          "toolbar.density_changed": 1,
          "toolbar.dpi_adapted": 1,
          "toolbar.size_adapted": 2
        },
        "observer-journal.db_rows": {
          "toolbar": [
            {
              "ts_utc": "2026-11-22T20:46:38.5764344+00:00",
              "torrent_id": "toolbar:size-5f8b2620df3443bb80709e4e859a22bc",
              "actor": "user",
              "evidence_json": "{\"trigger\":\"size\",\"width\":1280,\"new_layout_engine\":false,\"polling_loop\":false,\"existing_path\":\"UpdateHeaderResponsiveLayout/ApplyToolbar\"}"
            },
            {
              "ts_utc": "2026-11-22T20:46:38.5790187+00:00",
              "torrent_id": "toolbar:size-9a7ea042c4aa4153a55e53fe75c0a4b2",
              "actor": "user",
              "evidence_json": "{\"trigger\":\"size\",\"width\":1100,\"new_layout_engine\":false,\"polling_loop\":false,\"existing_path\":\"UpdateHeaderResponsiveLayout/ApplyToolbar\"}"
            },
            {
              "ts_utc": "2026-11-22T20:46:38.5799774+00:00",
              "torrent_id": "toolbar:dpi-b4a2759e244f4d169e81e26bdb2f62bf",
              "actor": "user",
              "evidence_json": "{\"trigger\":\"dpi\",\"width\":1280,\"new_layout_engine\":false,\"polling_loop\":false,\"existing_path\":\"UpdateHeaderResponsiveLayout/ApplyToolbar\"}"
            },
            {
              "ts_utc": "2026-11-22T20:46:38.5808884+00:00",
              "torrent_id": "toolbar:density-db0c732571a748c2bd80d5c2b0801a37",
              "actor": "user",
              "evidence_json": "{\"density\":\"Normal\",\"source\":\"smoke-toolbar-hook\",\"new_layout_engine\":false,\"mainwindow_rewrite\":false,\"no_rebind\":true}"
            }
          ]
        }
      },
      "journal_unchanged_across_idle": true,
      "persisted_profile_snapshot": {
        "settings.json": {
          "DefaultConnections": 8,
          "MaxConcurrentDownloads": 3,
          "DefaultDirectory": "C:\\Users\\Akash\\AppData\\Local\\Temp\\Gannet-TestRuns\\f2e6d1d07f1d48eeaeb59114a7cf4938\\downloads",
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
        }
      },
      "process_stop": "taskkill_pid_tree",
      "proc_returncode_at_capture": 1,
      "stdout_tail": "",
      "stderr_tail": ""
    },
    "scenario-ui-observation-real-resize-only": {
      "scenario": "scenario-ui-observation",
      "captured_utc_range": "2026-11-22T20:46:00Z/2026-11-22T20:49:55Z",
      "source": "DeskPet foreground UIA inspection + physical window resize of the FRESHLY BUILT shipped Gannet.Shell.exe in --test-mode with a disposable profile; no smoke switches, no event injection, no synthetic UI state",
      "profile": "C:\\Users\\Akash\\AppData\\Local\\Temp\\Gannet-TestRuns\\2a15205ebdb446ceb321cc6fe07c4f18",
      "shipped_exe": "C:\\Users\\Akash\\AppData\\Local\\Temp\\opencode\\q95-engine-shipped\\Gannet.Shell.exe",
      "shipped_exe_sha256": "8068ae074984a202a88673c22bc1d6c480ec921761031845da120487f62fa606",
      "shipped_shell_dll_sha256": "06ab3698cc318ca1ff80e5e4d9c702c5dc2172a98fc660b55fc9b9abfa06e536",
      "shipped_core_dll_sha256": "fd7462d06175a68ecd86e0f75104414c1b0e898a04a9ecdbdbd87997e4adf50",
      "cli": "--test-mode --test-profile C:\\Users\\Akash\\AppData\\Local\\Temp\\Gannet-TestRuns\\2a15205ebdb446ceb321cc6fe07c4f18",
      "app_pid": 34512,
      "main_window_hwnd": 6687332,
      "execution_mode": "foreground",
      "deskpet_observations": [
        {
          "snapshot_id": "snap_305",
          "captured_utc": "2026-11-22T20:47:29.5479858+00:00",
          "target": "main window at 1280x800 (bounds 320,140,1280,800)",
          "fact": "existing toolbar entries present with unchanged AutomationIds",
          "elements": [
            {
              "name": "Customize toolbar",
              "automationId": "CustomizeToolbarButton",
              "type": "Button",
              "bounds": {
                "x": 1555,
                "y": 223,
                "width": 28,
                "height": 28
              }
            },
            {
              "name": "ToolbarResumeButton parent tooltip 'Resume all downloads'",
              "automationId": "ToolbarResumeButton",
              "type": "Button",
              "bounds": {
                "x": 344,
                "y": 221,
                "width": 87,
                "height": 32
              }
            },
            {
              "name": "Site Grabber",
              "automationId": "ToolbarGrabberButton",
              "type": "Button",
              "bounds": {
                "x": 686,
                "y": 221,
                "width": 74,
                "height": 32
              }
            },
            {
              "name": "Settings",
              "automationId": "ToolbarSettingsButton",
              "type": "Button",
              "bounds": {
                "x": 1009,
                "y": 221,
                "width": 74,
                "height": 32
              }
            }
          ]
        },
        {
          "snapshot_id": "snap_307",
          "fact": "click 'More actions' (OverflowButton) opened the shipped context menu popup",
          "opened_window_hwnd": 33622172,
          "verification_outcome": "modal_opened",
          "confidence": 0.96
        },
        {
          "snapshot_id": "snap_308",
          "captured_utc": "2026-11-22T20:47:47.7565046+00:00",
          "target": "context menu popup hwnd 33622172",
          "fact": "EXISTING customize-toolbar menu entry present, no AutomationId assigned (matches MainWindow.xaml:473-474 Tag=customize-toolbar / Click=OnCustomizeToolbar); AT-13 unchanged",
          "elements": [
            {
              "name": "Customize toolbar…",
              "automationId": null,
              "type": "MenuItem",
              "bounds": {
                "x": 456,
                "y": 662,
                "width": 249,
                "height": 32
              }
            },
            {
              "name": "Compact view density",
              "automationId": "CompactDensityMenuItem",
              "type": "MenuItem",
              "bounds": {
                "x": 456,
                "y": 694,
                "width": 249,
                "height": 32
              }
            }
          ]
        },
        {
          "snapshot_id": "snap_311",
          "captured_utc": "2026-11-22T20:48:07.8410894+00:00",
          "target": "Advanced Panels submenu popup hwnd 3213470",
          "fact": "new panel entry present with its NEW AutomationId; neighbouring shipped panel ids unchanged (no rebind)",
          "elements": [
            {
              "name": "Responsive Toolbar",
              "automationId": "PANEL-TOOLBAR-MENU",
              "type": "MenuItem",
              "bounds": {
                "x": 224,
                "y": 1202,
                "width": 204,
                "height": 32
              }
            },
            {
              "name": "Site Grabber (F22)",
              "automationId": "PANEL-GRABBER-MENU",
              "type": "MenuItem",
              "bounds": {
                "x": 224,
                "y": 1170,
                "width": 204,
                "height": 32
              }
            },
            {
              "name": "DVR Snapshot Recorder",
              "automationId": "PANEL-DVR-MENU",
              "type": "MenuItem",
              "bounds": {
                "x": 224,
                "y": 1138,
                "width": 204,
                "height": 32
              }
            }
          ]
        },
        {
          "snapshot_id": "snap_313",
          "fact": "PANEL-TOOLBAR-MENU invoked via UIA InvokePattern (physical mouse refused: menu item offscreen); opened the real panel",
          "opened_window_hwnd": 12191074,
          "opened_window_title": "Responsive Toolbar",
          "verification_outcome": "dismissed",
          "confidence": 0.98
        },
        {
          "snapshot_id": "snap_314",
          "captured_utc": "2026-11-22T20:49:06.2054827+00:00",
          "target": "panel hwnd 12191074",
          "fact": "all shipped panel AutomationIds present on the real dialog",
          "elements": [
            {
              "name": "Responsive Toolbar",
              "automationId": "ToolbarResponsiveDialog",
              "type": "Window",
              "bounds": {
                "x": 640,
                "y": 310,
                "width": 640,
                "height": 460
              }
            },
            {
              "name": "Enable responsive toolbar features",
              "automationId": "ToolbarMasterToggle",
              "type": "CheckBox"
            },
            {
              "name": "",
              "automationId": "ToolbarDensityToggle",
              "type": "ComboBox"
            },
            {
              "name": "Customize toolbar…",
              "automationId": "ToolbarCustomizeEntry",
              "type": "Button",
              "bounds": {
                "x": 664,
                "y": 536,
                "width": 132,
                "height": 30
              }
            }
          ]
        },
        {
          "snapshot_id": "snap_315",
          "captured_utc": "2026-11-22T20:49:13.0816156+00:00",
          "target": "panel hwnd 12191074",
          "fact": "honest-limit status text present on the real dialog",
          "elements": [
            {
              "name": "Size-based density is already shipped; DPI changes reuse that existing path. Density changes are user-initiated only.",
              "automationId": "ToolbarStatusDisplay",
              "type": "Text"
            }
          ]
        },
        {
          "snapshot_id": "snap_316",
          "fact": "invoking the panel's ToolbarCustomizeEntry reopened the EXISTING shipped Customize Toolbar dialog (no new dialog, no AutomationId rebind)",
          "opened_window_hwnd": 33687708,
          "opened_window_title": "Customize Toolbar",
          "verification_outcome": "modal_opened",
          "confidence": 0.96
        },
        {
          "snapshot_id": "snap_317",
          "captured_utc": "2026-11-22T20:49:27.4486108+00:00",
          "target": "existing Customize Toolbar dialog hwnd 33687708",
          "fact": "shipped ToolbarCustomizationDialog controls unchanged",
          "elements": [
            {
              "name": "Small buttons and text",
              "automationId": "StyleMedium",
              "type": "RadioButton"
            },
            {
              "name": "Large buttons and text",
              "automationId": "StyleLargeText",
              "type": "RadioButton"
            },
            {
              "name": "Grabber",
              "automationId": "ItemGrabber",
              "type": "CheckBox"
            },
            {
              "name": "Apply",
              "automationId": null,
              "type": "Button",
              "bounds": {
                "x": 1059,
                "y": 731,
                "width": 84,
                "height": 34
              }
            }
          ],
          "dismissed_via": "Cancel (el_Button_Cancel_80e15c), verification outcome dismissed, confidence 0.98"
        },
        {
          "snapshot_id": "snap_318",
          "captured_utc": "2026-11-22T20:49:54.0168502+00:00",
          "target": "main window hwnd 6687332 after REAL physical resize",
          "requested_bounds": {
            "x": 320,
            "y": 140,
            "width": 800,
            "height": 800
          },
          "actual_bounds": {
            "x": 320,
            "y": 140,
            "width": 900,
            "height": 800
          },
          "note": "WPF min-width clamped 800 -> 900; windowGeometryChanged=true, geometryChanged=true",
          "fact": "real SizeChanged drove the SHIPPED toolbar layout: every toolbar button collapsed from labelled width to 28px icon width; automationIds unchanged",
          "before_after_button_widths": [
            {
              "automationId": "ToolbarResumeButton",
              "name": "Resume all downloads",
              "width_before": 87,
              "width_after": 28,
              "bounds_after": {
                "x": 344,
                "y": 221,
                "width": 28,
                "height": 32
              }
            },
            {
              "automationId": "ToolbarStopButton",
              "name": "Stop all downloads",
              "width_before": 71,
              "width_after": 28
            },
            {
              "automationId": "ToolbarGrabberButton",
              "name": "Site Grabber",
              "width_before": 74,
              "width_after": 28
            },
            {
              "automationId": "ToolbarImportButton",
              "name": "Import URL list",
              "width_before": 66,
              "width_after": 28
            },
            {
              "automationId": "ToolbarAppearanceButton",
              "name": "Appearance",
              "width_before": 93,
              "width_after": 28
            },
            {
              "automationId": "ToolbarSettingsButton",
              "name": "Settings",
              "width_before": 74,
              "width_after": 28
            },
            {
              "automationId": "ToolbarCapsButton",
              "name": "Effective caps",
              "width_before": 57,
              "width_after": 28
            }
          ],
          "customize_toolbar_entry_still_present": {
            "automationId": "CustomizeToolbarButton",
            "bounds": {
              "x": 1175,
              "y": 223,
              "width": 28,
              "height": 28
            }
          }
        }
      ],
      "profile_journal_after_real_resize": {
        "database": "C:\\Users\\Akash\\AppData\\Local\\Temp\\Gannet-TestRuns\\2a15205ebdb446ceb321cc6fe07c4f18\\journal\\observer-journal.db",
        "query": "select ts_utc, kind, torrent_id, actor, evidence_json from events where kind like 'toolbar.%' order by seq",
        "rows": [
          {
            "ts_utc": "2026-11-22T20:49:47.6437669+00:00",
            "kind": "toolbar.size_adapted",
            "torrent_id": "toolbar:size-24f02b918f3840539cd992d6bbe7c8c7",
            "actor": "user",
            "evidence_json": "{\"trigger\":\"size\",\"width\":900,\"new_layout_engine\":false,\"polling_loop\":false,\"existing_path\":\"UpdateHeaderResponsiveLayout/ApplyToolbar\"}"
          }
        ],
        "row_count": 1,
        "dpi_rows": 0,
        "injected_events": 0,
        "note": "The ONLY toolbar journal row in this UI-only profile came from the one physical DeskPet window resize. No smoke switches were passed; no event was injected."
      },
      "process_stop": "taskkill /PID 34512 /T /F -> SUCCESS; process absent afterwards",
      "other_gannet_instances": "A pre-existing Gannet.Shell instance at hwnd 16911802 / pid 13580 from r95ui-build was observed but never touched by this harness.",
      "honest_limits": "UIA inspection observes the real shipped controls and AutomationIds. The panel was opened through the real PANEL-TOOLBAR-MENU via UIA InvokePattern because its menu item was laid out below the physical screen after the Advanced Panels submenu opened; no UI state was fabricated. The shipped Customize Toolbar dialog was opened and dismissed with Cancel (no settings committed). NO self-acceptance; owner acceptance pending."
    }
  }
}
```
