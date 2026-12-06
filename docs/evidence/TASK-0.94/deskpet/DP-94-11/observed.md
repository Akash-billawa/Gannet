# DP-94-11 — observed (REAL-ENGINE)

Verbatim extract from `docs/evidence/TASK-0.94/integration/Q94-engine-proofs.json` → `dp["DP-11"]`. Generated from the shipped app's own smoke report, GrabberProjectStore result, downloads.json, journal DB and loopback HTTP counters. No interpretation added here. NO self-acceptance; owner acceptance pending.

```json
{
  "tier": "REAL-ENGINE",
  "composition": "shipped",
  "composition_qualifier": "shipped",
  "captured_utc": "2026-11-22T19:50:50Z",
  "claim": "DP-11 real stop on user action: shipped StopCrawl(user_stop) -> journal grabber.crawl_stopped; readback.",
  "verdict": "PASS",
  "measured": {
    "scenario-user-stop": {
      "scenario": "scenario-user-stop",
      "profile": "C:\\Users\\Akash\\AppData\\Local\\Temp\\Gannet-TestRuns\\10c4feeb863f41318a755625cbad7c2b",
      "shipped_exe": "C:\\Users\\Akash\\AppData\\Local\\Temp\\opencode\\q94-shipped\\Gannet.Shell.exe",
      "shipped_exe_sha256": "8068ae074984a202a88673c22bc1d6c480ec921761031845da120487f62fa606",
      "shipped_shell_dll_sha256": "4098c359c78ccdcf13a3a128644d2a5f19556aaf2b22a0bae73899859d62d82f",
      "shipped_core_dll_sha256": "353aaa1960d98f20145ad085c53377bd9daf6b1b989a11613708daf0c664dbbe",
      "cli": "--test-mode --test-profile C:\\Users\\Akash\\AppData\\Local\\Temp\\Gannet-TestRuns\\10c4feeb863f41318a755625cbad7c2b --smoke-grabber-report C:\\Users\\Akash\\AppData\\Local\\Temp\\Gannet-TestRuns\\10c4feeb863f41318a755625cbad7c2b\\grabber-ui-report.json --smoke-grabber-url http://127.0.0.1:26668/index.html --smoke-grabber-depth 3 --smoke-grabber-breadth 100 --smoke-grabber-user-stop",
      "app_pid": 29128,
      "report_path": "C:\\Users\\Akash\\AppData\\Local\\Temp\\Gannet-TestRuns\\10c4feeb863f41318a755625cbad7c2b\\grabber-ui-report.json",
      "hook_report": {
        "HOOK": "GrabberUiSmoke/AutoSmokeGrabberUiAsync",
        "HOOK_REVISION": "TASK-0.94/F22 (test-mode-only: real shipped crawler + store + journal + add path)",
        "PROFILE_ROOT": "C:\\Users\\Akash\\AppData\\Local\\Temp\\Gannet-TestRuns\\10c4feeb863f41318a755625cbad7c2b",
        "TEST_MODE_ENABLED": true,
        "INJECTED_SOURCE": "test-mode injected seed URL/content via --smoke-grabber-url (a real locally-served small site); depth/breadth via --smoke-grabber-depth/--smoke-grabber-breadth. The shipped GrabberCrawler, GrabberProjectStore, journal and AddDownloadAsync rows are real — no new engine, muxer, probe, download path or polling loop.",
        "SEED_URL_ARG": "http://127.0.0.1:26668/index.html",
        "DEPTH_ARG": 3,
        "BREADTH_ARG": 100,
        "USER_STOP_ARG": true,
        "VIA_EDGE_ARG": false,
        "NO_POLLING_LOOP": true,
        "NO_BACKGROUND_CRAWL": true,
        "STATIC_EDGE_SUBSCRIBER_COUNT": 1,
        "HOST_WIRED": true,
        "MASTER_ENABLED": true,
        "CONFIG_VALID": true,
        "STORE_EXISTS": false,
        "HONEST_LIMITS_VERBATIM": "This is a bounded, user-initiated crawl that drives the EXISTING shipped GrabberCrawler engine — it adds no new crawler engine, no new download path, and no background polling loop. Discovered media is handed to the normal download pipeline. Scope is bounded: current-site and other-site depth levels, MaxPages/MaxFiles breadth-equivalent limits, robots.txt respect (when configured), and same-domain scoping. Crawling is pre-crawl scoped only — no mid-crawl mutation. There is no automatic crawling; you must explicitly invoke it. If Gannet closes, the crawl stops; a crawl that exceeds depth/breadth or is disallowed by robots.txt is never rendered as in-progress.",
        "START_COUNT_BEFORE": 0,
        "STOP_COUNT_BEFORE": 0,
        "REQUEST_PUBLISHED": true,
        "START_COUNT_DELTA": 1,
        "STARTED_JOURNAL_ROWS": 1,
        "USER_STOP_INVOKED": true,
        "USER_STOP_JOURNAL_BEFORE": 0,
        "USER_STOP_JOURNAL_AFTER": 1,
        "USER_STOP_JOURNAL_DELTA": 1,
        "USER_STOP_JOURNAL_EVIDENCE": [
          "{\"stop_reason\":\"user_stop\",\"discovered\":0,\"new_download_path\":false}"
        ],
        "LAST_REQUEST_SEED_URL": "http://127.0.0.1:26668/index.html",
        "LAST_REQUEST_MAX_DEPTH": 3,
        "LAST_REQUEST_MAX_BREADTH": 100,
        "LAST_REQUEST_RESPECT_ROBOTS": true,
        "LAST_REQUEST_SAME_DOMAIN": true,
        "LAST_REQUEST_SOURCE": "smoke-grabber-ui",
        "IS_USER_INITIATED": true,
        "SCOPE_VALID": true,
        "RESULT_STATUS": "stopped",
        "RESULT_STOP_REASON": "user_stop",
        "STOP_COUNT_DELTA": 1,
        "LAST_RESULT_STOP_REASON": "user_stop",
        "DISCOVERED_URL_COUNT": 0,
        "JOURNAL_EMISSION_COUNT": 2,
        "PERSISTED_RESULT_EXISTS": false,
        "PERSISTED_START_URL": "",
        "PERSISTED_PAGE_COUNT": 0,
        "PERSISTED_FILE_COUNT": 0,
        "PERSISTED_ISSUE_COUNT": 0,
        "PERSISTED_TRUNCATED": false,
        "PERSISTED_DISCOVERED_URL_COUNT": 0,
        "DISCOVERY_COUNTS_AGREE": true,
        "JOURNAL_ROWS": {
          "grabber.crawl_started": 1,
          "grabber.crawl_stopped": 1,
          "grabber.scope_exhausted": 0,
          "grabber.url_discovered": 0,
          "grabber.download_initiated": 0,
          "grabber.config_changed": 0,
          "grabber.flag_changed": 0,
          "grabber.recovered": 0,
          "grabber.invalid_store": 0
        },
        "DOWNLOAD_INITIATED_COUNT": 0,
        "DOWNLOAD_ROWS": [],
        "DOWNLOAD_TARGET_EXTENSIONS": [],
        "NO_NEW_DOWNLOAD_PATH": true,
        "STREAM_ROW_REUSED": false,
        "DONE": 1
      },
      "hook_report_raw": "{\n  \"HOOK\": \"GrabberUiSmoke/AutoSmokeGrabberUiAsync\",\n  \"HOOK_REVISION\": \"TASK-0.94/F22 (test-mode-only: real shipped crawler \\u002B store \\u002B journal \\u002B add path)\",\n  \"PROFILE_ROOT\": \"C:\\\\Users\\\\Akash\\\\AppData\\\\Local\\\\Temp\\\\Gannet-TestRuns\\\\10c4feeb863f41318a755625cbad7c2b\",\n  \"TEST_MODE_ENABLED\": true,\n  \"INJECTED_SOURCE\": \"test-mode injected seed URL/content via --smoke-grabber-url (a real locally-served small site); depth/breadth via --smoke-grabber-depth/--smoke-grabber-breadth. The shipped GrabberCrawler, GrabberProjectStore, journal and AddDownloadAsync rows are real \\u2014 no new engine, muxer, probe, download path or polling loop.\",\n  \"SEED_URL_ARG\": \"http://127.0.0.1:26668/index.html\",\n  \"DEPTH_ARG\": 3,\n  \"BREADTH_ARG\": 100,\n  \"USER_STOP_ARG\": true,\n  \"VIA_EDGE_ARG\": false,\n  \"NO_POLLING_LOOP\": true,\n  \"NO_BACKGROUND_CRAWL\": true,\n  \"STATIC_EDGE_SUBSCRIBER_COUNT\": 1,\n  \"HOST_WIRED\": true,\n  \"MASTER_ENABLED\": true,\n  \"CONFIG_VALID\": true,\n  \"STORE_EXISTS\": false,\n  \"HONEST_LIMITS_VERBATIM\": \"This is a bounded, user-initiated crawl that drives the EXISTING shipped GrabberCrawler engine \\u2014 it adds no new crawler engine, no new download path, and no background polling loop. Discovered media is handed to the normal download pipeline. Scope is bounded: current-site and other-site depth levels, MaxPages/MaxFiles breadth-equivalent limits, robots.txt respect (when configured), and same-domain scoping. Crawling is pre-crawl scoped only \\u2014 no mid-crawl mutation. There is no automatic crawling; you must explicitly invoke it. If Gannet closes, the crawl stops; a crawl that exceeds depth/breadth or is disallowed by robots.txt is never rendered as in-progress.\",\n  \"START_COUNT_BEFORE\": 0,\n  \"STOP_COUNT_BEFORE\": 0,\n  \"REQUEST_PUBLISHED\": true,\n  \"START_COUNT_DELTA\": 1,\n  \"STARTED_JOURNAL_ROWS\": 1,\n  \"USER_STOP_INVOKED\": true,\n  \"USER_STOP_JOURNAL_BEFORE\": 0,\n  \"USER_STOP_JOURNAL_AFTER\": 1,\n  \"USER_STOP_JOURNAL_DELTA\": 1,\n  \"USER_STOP_JOURNAL_EVIDENCE\": [\n    \"{\\u0022stop_reason\\u0022:\\u0022user_stop\\u0022,\\u0022discovered\\u0022:0,\\u0022new_download_path\\u0022:false}\"\n  ],\n  \"LAST_REQUEST_SEED_URL\": \"http://127.0.0.1:26668/index.html\",\n  \"LAST_REQUEST_MAX_DEPTH\": 3,\n  \"LAST_REQUEST_MAX_BREADTH\": 100,\n  \"LAST_REQUEST_RESPECT_ROBOTS\": true,\n  \"LAST_REQUEST_SAME_DOMAIN\": true,\n  \"LAST_REQUEST_SOURCE\": \"smoke-grabber-ui\",\n  \"IS_USER_INITIATED\": true,\n  \"SCOPE_VALID\": true,\n  \"RESULT_STATUS\": \"stopped\",\n  \"RESULT_STOP_REASON\": \"user_stop\",\n  \"STOP_COUNT_DELTA\": 1,\n  \"LAST_RESULT_STOP_REASON\": \"user_stop\",\n  \"DISCOVERED_URL_COUNT\": 0,\n  \"JOURNAL_EMISSION_COUNT\": 2,\n  \"PERSISTED_RESULT_EXISTS\": false,\n  \"PERSISTED_START_URL\": \"\",\n  \"PERSISTED_PAGE_COUNT\": 0,\n  \"PERSISTED_FILE_COUNT\": 0,\n  \"PERSISTED_ISSUE_COUNT\": 0,\n  \"PERSISTED_TRUNCATED\": false,\n  \"PERSISTED_DISCOVERED_URL_COUNT\": 0,\n  \"DISCOVERY_COUNTS_AGREE\": true,\n  \"JOURNAL_ROWS\": {\n    \"grabber.crawl_started\": 1,\n    \"grabber.crawl_stopped\": 1,\n    \"grabber.scope_exhausted\": 0,\n    \"grabber.url_discovered\": 0,\n    \"grabber.download_initiated\": 0,\n    \"grabber.config_changed\": 0,\n    \"grabber.flag_changed\": 0,\n    \"grabber.recovered\": 0,\n    \"grabber.invalid_store\": 0\n  },\n  \"DOWNLOAD_INITIATED_COUNT\": 0,\n  \"DOWNLOAD_ROWS\": [],\n  \"DOWNLOAD_TARGET_EXTENSIONS\": [],\n  \"NO_NEW_DOWNLOAD_PATH\": true,\n  \"STREAM_ROW_REUSED\": false,\n  \"DONE\": 1\n}",
      "seed_url_arg": "http://127.0.0.1:26668/index.html",
      "depth_arg": 3,
      "breadth_arg": 100,
      "user_stop_arg": true,
      "via_edge_arg": false,
      "site_manifest": {
        "/robots.txt": {
          "sha256": "13c3032170d6da956ff50a877321447a01aad9464cd5a43d24802e9b7ecc63f5",
          "bytes": 83,
          "content_type": "text/plain",
          "first16_hex": "557365722d6167656e743a202a0a4469",
          "saved_file": "C:\\Users\\Akash\\AppData\\Local\\Temp\\opencode\\q94-engine-harness\\generated\\site\\robots.txt"
        },
        "/index.html": {
          "sha256": "e2d0061b19fbcfddea509c821cdfb034cd604b4f77453b598b4143cd62b11af4",
          "bytes": 275,
          "content_type": "text/html",
          "first16_hex": "3c21646f63747970652068746d6c3e3c",
          "saved_file": "C:\\Users\\Akash\\AppData\\Local\\Temp\\opencode\\q94-engine-harness\\generated\\site\\index.html"
        },
        "/level1.html": {
          "sha256": "21a7b1e4d27825e9008c9b874186c7648f4dec146d5a42ef70b79e042789f15f",
          "bytes": 175,
          "content_type": "text/html",
          "first16_hex": "3c21646f63747970652068746d6c3e3c",
          "saved_file": "C:\\Users\\Akash\\AppData\\Local\\Temp\\opencode\\q94-engine-harness\\generated\\site\\level1.html"
        },
        "/level2.html": {
          "sha256": "9c819979e8d85379c66fb7bf66e460ac77de3c451d58f37e36db79deb00fee3d",
          "bytes": 175,
          "content_type": "text/html",
          "first16_hex": "3c21646f63747970652068746d6c3e3c",
          "saved_file": "C:\\Users\\Akash\\AppData\\Local\\Temp\\opencode\\q94-engine-harness\\generated\\site\\level2.html"
        },
        "/level3.html": {
          "sha256": "ba0dec316540062c44140ba17a9fe0c06828a87bc225c32e651ca8229c6e2c7d",
          "bytes": 132,
          "content_type": "text/html",
          "first16_hex": "3c21646f63747970652068746d6c3e3c",
          "saved_file": "C:\\Users\\Akash\\AppData\\Local\\Temp\\opencode\\q94-engine-harness\\generated\\site\\level3.html"
        },
        "/level4.html": {
          "sha256": "37ed8a8a0f06d6867848d9731f0701460bf0560fa3d13bb51a5f3648fec77f25",
          "bytes": 123,
          "content_type": "text/html",
          "first16_hex": "3c21646f63747970652068746d6c3e3c",
          "saved_file": "C:\\Users\\Akash\\AppData\\Local\\Temp\\opencode\\q94-engine-harness\\generated\\site\\level4.html"
        },
        "/secret/blocked.html": {
          "sha256": "450369f707de2b6d12a380b0d7a2a9c2ae4f75bf4f398bd5de2a1e99730c233e",
          "bytes": 141,
          "content_type": "text/html",
          "first16_hex": "3c21646f63747970652068746d6c3e3c",
          "saved_file": "C:\\Users\\Akash\\AppData\\Local\\Temp\\opencode\\q94-engine-harness\\generated\\site\\blocked.html"
        },
        "/media/sample.mp4": {
          "sha256": "eb43d0d6ee8d3d62909beaf4efc250aa3bcafa7c9b48d7ece1af256005f22e07",
          "bytes": 988,
          "content_type": "video/mp4",
          "first16_hex": "000000186674797069736f6d00000200",
          "saved_file": "C:\\Users\\Akash\\AppData\\Local\\Temp\\opencode\\q94-engine-harness\\generated\\site\\sample.mp4"
        },
        "/media/sample.mp3": {
          "sha256": "7071aba5ae6117525330c40f7bd937ac83a26f89109955153843392a101bec8a",
          "bytes": 970,
          "content_type": "audio/mpeg",
          "first16_hex": "494433040000000000005245414c2d4d",
          "saved_file": "C:\\Users\\Akash\\AppData\\Local\\Temp\\opencode\\q94-engine-harness\\generated\\site\\sample.mp3"
        },
        "/media/sample.zip": {
          "sha256": "901a87326a5d755ab99daef54387e2d2053c15941f0a26212f04fbc3f267fb5a",
          "bytes": 177,
          "content_type": "application/zip",
          "first16_hex": "504b0304140000000800800a775d4e11",
          "saved_file": "C:\\Users\\Akash\\AppData\\Local\\Temp\\opencode\\q94-engine-harness\\generated\\site\\sample.zip"
        },
        "/secret/blocked.zip": {
          "sha256": "901a87326a5d755ab99daef54387e2d2053c15941f0a26212f04fbc3f267fb5a",
          "bytes": 177,
          "content_type": "application/zip",
          "first16_hex": "504b0304140000000800800a775d4e11",
          "saved_file": "C:\\Users\\Akash\\AppData\\Local\\Temp\\opencode\\q94-engine-harness\\generated\\site\\blocked.zip"
        }
      },
      "http_counts_at_report": {
        "/robots.txt": 0,
        "/index.html": 0,
        "/level1.html": 0,
        "/level2.html": 0,
        "/level3.html": 0,
        "/level4.html": 0,
        "/secret/blocked.html": 0,
        "/media/sample.mp4": 0,
        "/media/sample.mp3": 0,
        "/media/sample.zip": 0,
        "/secret/blocked.zip": 0
      },
      "http_method_counts_at_report": {},
      "http_counts": {
        "/robots.txt": 0,
        "/index.html": 0,
        "/level1.html": 0,
        "/level2.html": 0,
        "/level3.html": 0,
        "/level4.html": 0,
        "/secret/blocked.html": 0,
        "/media/sample.mp4": 0,
        "/media/sample.mp3": 0,
        "/media/sample.zip": 0,
        "/secret/blocked.zip": 0
      },
      "http_method_counts": {},
      "http_counts_after_3s_idle": {
        "/robots.txt": 0,
        "/index.html": 0,
        "/level1.html": 0,
        "/level2.html": 0,
        "/level3.html": 0,
        "/level4.html": 0,
        "/secret/blocked.html": 0,
        "/media/sample.mp4": 0,
        "/media/sample.mp3": 0,
        "/media/sample.zip": 0,
        "/secret/blocked.zip": 0
      },
      "http_method_counts_after_3s_idle": {},
      "persisted_results": [],
      "persisted_download_rows": [],
      "persisted_row_labels": [],
      "journal_grabber": {
        "grabber.crawl_started": [
          {
            "ts": "2026-11-22T19:50:17.8808712+00:00",
            "torrent_id": "grabber-ui-517d76f0f4324506b9202d64314494c5",
            "actor": "user",
            "evidence": "{\"seed_url\":\"http://[REDACTED-IP]:26668/index.html\",\"max_depth\":3,\"max_breadth\":100,\"respect_robots\":true,\"same_domain\":true,\"new_crawler_engine\":false,\"new_download_path\":false,\"source\":\"smoke-grabber-ui\"}"
          }
        ],
        "grabber.crawl_stopped": [
          {
            "ts": "2026-11-22T19:50:17.8850260+00:00",
            "torrent_id": "grabber-ui-517d76f0f4324506b9202d64314494c5",
            "actor": "user",
            "evidence": "{\"stop_reason\":\"user_stop\",\"discovered\":0,\"new_download_path\":false}"
          }
        ],
        "grabber.scope_exhausted": [],
        "grabber.url_discovered": [],
        "grabber.download_initiated": [],
        "grabber.config_changed": [],
        "grabber.flag_changed": [],
        "grabber.recovered": [],
        "grabber.invalid_store": []
      },
      "stdout_tail": "",
      "stderr_tail": ""
    }
  },
  "readback": {
    "source": "SHIPPED app's own --smoke-grabber-* JSON witness + its own GrabberProjectStore <profile>\\grabber\\<projectId>.json result + downloads.json + journal observer-journal.db grabber.* rows + loopback HTTP request counters, read back by the harness from disposable --test-mode --test-profile profiles. Cases: scenario-user-stop.",
    "composition": "shipped"
  },
  "proven_subset": [
    "TEST-MODE-ONLY --smoke-grabber-user-stop invoked the shipped host.StopCrawl(projectId, GrabberFacts.StopUser, 0) immediately after the pre-crawl intent; USER_STOP_INVOKED=True, USER_STOP_JOURNAL_BEFORE=0 -> USER_STOP_JOURNAL_AFTER=1 (delta=1).",
    "Hook readback: RESULT_STATUS='stopped', RESULT_STOP_REASON='user_stop', STOP_COUNT_DELTA=1, LAST_RESULT_STOP_REASON='user_stop'; JOURNAL_ROWS grabber.crawl_stopped=1 and grabber.scope_exhausted=0 (a user stop is never relabelled as scope exhaustion).",
    "Journal DB readback: grabber.crawl_stopped evidence_json verbatim = {\"stop_reason\":\"user_stop\",\"discovered\":0,\"new_download_path\":false}; grabber.crawl_started=1 with actor='user' and source='smoke-grabber-ui'.",
    "The shipped cancellation reached the shipped engine: all per-scenario HTTP counters are 0 (including /robots.txt and /index.html), PERSISTED_RESULT_EXISTS=False and there are no download rows — CrawlAsync aborted on the pre-cancelled token before any fetch."
  ],
  "not_proven": [],
  "scope_notes": [
    "The stop is requested immediately after intent publication (deterministic, before any fetch) rather than mid-page-fetch; it is still the shipped StopCrawl -> CTS.Cancel -> GrabberCrawler.CrawlAsync cancellation chain, with no new stop path, timer or background task."
  ],
  "blocker": "None for DP-11: the shipped user-stop method, journal row and engine cancellation are all measured.",
  "reason": "PASS: shipped StopCrawl(user_stop) produced a real grabber.crawl_stopped journal row, STOP_COUNT_DELTA=1 and zero engine fetches. NO self-acceptance; owner acceptance pending."
}
```
