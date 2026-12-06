# DP-96-11 — observed (REAL-ENGINE)

Verbatim extract from `docs/evidence/TASK-0.96/integration/Q96-engine-proofs.json` → `dp["DP-11"]`. Generated from the shipped app's own smoke report, profile journal/settings store and DeskPet foreground UIA inspection. No interpretation added here. NO self-acceptance; owner acceptance pending.

```json
{
  "tier": "REAL-ENGINE",
  "composition": "shipped",
  "composition_qualifier": "shipped",
  "captured_utc": "2026-11-22T21:43:28Z",
  "claim": "DP-11 no new polling loop: exact journal/event counts unchanged across 3s idle, zero Timer/DispatcherTimer in F26 production sources (the F11 schedule timer is unrelated — disclosed).",
  "verdict": "PASS",
  "reason": "MEASURED + READBACK: all three engine scenarios recorded journal_unchanged_across_idle=true — the journal snapshot after a 3 s idle window following process stop is byte-for-byte identical to the snapshot at report time (e.g. wired: speedgraph.sample_processed=2, history_pruned=1, display_toggled=1, config_changed=2, flag_changed=1, with zero for recovered/invalid_store). Journal counts exactly match the dispatched events (2 sample_processed = one injected-source direct call + one real forwarded row event; 1 history_pruned; 1 display_toggled); there are no surplus speedgraph rows. Source scan of all F26 production sources returned 0 Timer/DispatcherTimer/Task.Delay/while(true) code matches. Pre-existing F11/F7 timers (schedule engine, SettingsService cap timer, row-refresh cadence) are unrelated and disclosed. Existing stress S1 artifact records background_polling=0 (context only).",
  "measured": {
    "source_anchors": "SettingsService.cs:202 SpeedGraph = new SpeedGraphHost(ProfileRoot.Root, _journal); :366 public SpeedGraphHost SpeedGraph { get; } — shipped composition root. MainWindow.xaml.cs:2688-2693 OnLoaded registers _manager.Rows.CollectionChanged -> OnSpeedGraphRowsCollectionChanged and subscribes every existing row; :2492-2512 Rows.CollectionChanged -> SubscribeSpeedGraphRow -> handler forwards ONLY PropertyChanged(\"SpeedText\") to SpeedGraphHost.OnSpeedTextChanged; :2465-2478 OnOpenSpeedGraph opens the new panel via PANEL-SPEED-GRAPH-MENU; :2485-2490 OnSpeedGraphDisplayToggleRequested consumes the shipped static edge and calls only the panel's own SetGraphVisible. SpeedGraphHost.cs:31-39 composition root (SpeedStore + SpeedGraphService + static DisplayToggleRequested edge); :49-63 event-driven OnSpeedTextChanged (parse -> RecordSample -> Prune on the same event); :67-90 parser for shipped HumanRate strings; :94-96 user-initiated RequestDisplay. Core/SpeedGraph/SpeedGraphService.cs:55-72 RecordSample journals speedgraph.sample_processed with source=\"PropertyChanged(SpeedText)\", polling=false, new_charting_engine=false and raises SamplePublished; :76-95 Prune journals speedgraph.history_pruned; :98-112 RequestDisplay journals speedgraph.display_toggled. Core/SpeedGraph/SpeedStore.cs:47-81 TrySave persists the config atomically. Views/SpeedGraphPanel.xaml.cs:84-118 renders built-in Polyline points ONLY on SamplePublished from the bounded Snapshot() — no DispatcherTimer, no periodic read.",
    "source_scan": {
      "pattern": "DispatcherTimer|System\\.Threading\\.Timer|System\\.Timers|Task\\.Delay|while\\s*\\(\\s*true",
      "files_scanned": [
        "src/Gannet.Core/SpeedGraph/SpeedGraphService.cs",
        "src/Gannet.Core/SpeedGraph/SpeedGraphModel.cs",
        "src/Gannet.Core/SpeedGraph/SpeedStore.cs",
        "src/Gannet.Core/SpeedGraph/SpeedDoctor.cs",
        "src/Gannet.Shell/SpeedGraphHost.cs",
        "src/Gannet.Shell/Views/SpeedGraphPanel.xaml.cs",
        "src/Gannet.Shell/Views/SpeedGraphPanel.xaml",
        "src/Gannet.Shell/SpeedGraphSmoke.cs (TEST-MODE-ONLY)"
      ],
      "matches_in_f26_sources": 0,
      "only_textual_hit": "Views/SpeedGraphPanel.xaml.cs:14 comment text 'no DispatcherTimer, no periodic read of SpeedText' — a comment, not code.",
      "unrelated_preexisting_timers": "SettingsService.cs:41 `_capsApplyTimer` (System.Threading.Timer) belongs to F7/F82 C1 cap application; MainWindow's existing row-refresh cadence is pre-existing UI plumbing. Neither was added by F26 and neither is a new F26 polling loop."
    },
    "stress_context": {
      "file": "docs/evidence/TASK-0.96/integration/Q96-stress-S1.json",
      "schema": "TASK-0.96/STRESS-S1/v1",
      "samples": 200,
      "buffer_count": 200,
      "pruned": 0,
      "journal_samples": 200,
      "journal_pruned": 0,
      "background_polling": 0,
      "result": "PASS",
      "use": "cited as pre-existing context only; not re-measured by this REAL-ENGINE package"
    },
    "scenario-wired": {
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
      "journal_emission_count_from_hook": 6
    },
    "scenario-display-off": {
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
      "journal_emission_count_from_hook": 5
    },
    "scenario-no-sample": {
      "journal_at_report": {
        "_files": [
          "C:\\Users\\Akash\\AppData\\Local\\Temp\\Gannet-TestRuns\\09961ce89d694df1a9ddb17e48f5360f\\journal\\observer-journal.db",
          "C:\\Users\\Akash\\AppData\\Local\\Temp\\Gannet-TestRuns\\09961ce89d694df1a9ddb17e48f5360f\\journal\\observer-journal.db-shm",
          "C:\\Users\\Akash\\AppData\\Local\\Temp\\Gannet-TestRuns\\09961ce89d694df1a9ddb17e48f5360f\\journal\\observer-journal.db-wal"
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
          "speedgraph.flag_changed": 2,
          "torrent.added": 1
        },
        "observer-journal.db_rows": {
          "speedgraph": [
            {
              "ts_utc": "2026-11-22T21:44:10.8080105+00:00",
              "torrent_id": "speedgraph:no-sample-b191fbb32bd84336bab7a6a54c8d5cf4",
              "actor": "user",
              "evidence_json": "{\"flag\":\"default_behavior\",\"reason\":\"no-sample\"}"
            },
            {
              "ts_utc": "2026-11-22T21:44:10.8094814+00:00",
              "torrent_id": "speedgraph:no-sample-7d869d33b7dc4b328681af7a45b4d546",
              "actor": "user",
              "evidence_json": "{\"flag\":\"default_behavior\",\"reason\":\"no-sample\"}"
            },
            {
              "ts_utc": "2026-11-22T21:44:10.8101999+00:00",
              "torrent_id": "speedgraph:display-05e0635999d141f3a69a5e0d288f64c5",
              "actor": "user",
              "evidence_json": "{\"visible\":true,\"source\":\"smoke-speedgraph-hook\",\"new_charting_engine\":false,\"mainwindow_rewrite\":false,\"no_rebind\":true}"
            },
            {
              "ts_utc": "2026-11-22T21:44:10.8326453+00:00",
              "torrent_id": "speedgraph:all",
              "actor": "user",
              "evidence_json": "{\"event_kind\":\"config_set\",\"valid\":true}"
            },
            {
              "ts_utc": "2026-11-22T21:44:10.8377011+00:00",
              "torrent_id": null,
              "actor": "system",
              "evidence_json": "{\"event_kind\":\"saved\",\"version\":1}"
            }
          ]
        }
      },
      "journal_after_3s_idle": {
        "_files": [
          "C:\\Users\\Akash\\AppData\\Local\\Temp\\Gannet-TestRuns\\09961ce89d694df1a9ddb17e48f5360f\\journal\\observer-journal.db",
          "C:\\Users\\Akash\\AppData\\Local\\Temp\\Gannet-TestRuns\\09961ce89d694df1a9ddb17e48f5360f\\journal\\observer-journal.db-shm",
          "C:\\Users\\Akash\\AppData\\Local\\Temp\\Gannet-TestRuns\\09961ce89d694df1a9ddb17e48f5360f\\journal\\observer-journal.db-wal"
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
          "speedgraph.flag_changed": 2,
          "torrent.added": 1
        },
        "observer-journal.db_rows": {
          "speedgraph": [
            {
              "ts_utc": "2026-11-22T21:44:10.8080105+00:00",
              "torrent_id": "speedgraph:no-sample-b191fbb32bd84336bab7a6a54c8d5cf4",
              "actor": "user",
              "evidence_json": "{\"flag\":\"default_behavior\",\"reason\":\"no-sample\"}"
            },
            {
              "ts_utc": "2026-11-22T21:44:10.8094814+00:00",
              "torrent_id": "speedgraph:no-sample-7d869d33b7dc4b328681af7a45b4d546",
              "actor": "user",
              "evidence_json": "{\"flag\":\"default_behavior\",\"reason\":\"no-sample\"}"
            },
            {
              "ts_utc": "2026-11-22T21:44:10.8101999+00:00",
              "torrent_id": "speedgraph:display-05e0635999d141f3a69a5e0d288f64c5",
              "actor": "user",
              "evidence_json": "{\"visible\":true,\"source\":\"smoke-speedgraph-hook\",\"new_charting_engine\":false,\"mainwindow_rewrite\":false,\"no_rebind\":true}"
            },
            {
              "ts_utc": "2026-11-22T21:44:10.8326453+00:00",
              "torrent_id": "speedgraph:all",
              "actor": "user",
              "evidence_json": "{\"event_kind\":\"config_set\",\"valid\":true}"
            },
            {
              "ts_utc": "2026-11-22T21:44:10.8377011+00:00",
              "torrent_id": null,
              "actor": "system",
              "evidence_json": "{\"event_kind\":\"saved\",\"version\":1}"
            }
          ]
        }
      },
      "journal_unchanged_across_idle": true,
      "journal_emission_count_from_hook": 4
    }
  }
}
```
