# DP-95-09 — observed (REAL-ENGINE)

Verbatim extract from `docs/evidence/TASK-0.95/integration/Q95-engine-proofs.json` → `dp["DP-09"]`. Generated from the shipped app's own smoke report, profile journal/settings and DeskPet foreground UIA inspection. No interpretation added here. NO self-acceptance; owner acceptance pending.

```json
{
  "tier": "REAL-ENGINE",
  "composition": "shipped",
  "composition_qualifier": "shipped",
  "captured_utc": "2026-11-22T20:49:54Z",
  "claim": "DP-09 real customize-toolbar flow works: existing OnCustomizeToolbar / customize-toolbar menu still functional after additive integration - prove via UIA/DeskPet that the existing entry is present and no AutomationId was rebound (AT-13).",
  "verdict": "PASS",
  "reason": "MEASURED + READBACK (DeskPet foreground UIA, real shipped app): the EXISTING 'Customize toolbar…' MenuItem is present with no AutomationId (matches MainWindow.xaml:473-474 Tag=customize-toolbar/Click=OnCustomizeToolbar), and the existing CustomizeToolbarButton, CompactDensityMenuItem and neighbouring panel ids are unchanged. The NEW entry uses only the new id PANEL-TOOLBAR-MENU. Invoking the panel's ToolbarCustomizeEntry reopened the EXISTING Customize Toolbar dialog (StyleMedium/StyleLargeText/ItemGrabber ids intact); it was dismissed with Cancel, committing no settings. No AutomationId was rebound.",
  "measured": {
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
```
