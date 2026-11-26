using System;
using System.Collections.Generic;
using System.Collections.Immutable;
using System.IO;
using System.Linq;
using System.Text.Json;
using System.Windows;
using ReaDM.Core.AudioExtract;
using ReaDM.Core.Balance;
using ReaDM.Core.DvrRecorder;
using ReaDM.Core.Engine;
using ReaDM.Core.Grabber;
using ReaDM.Core.Health;
using ReaDM.Core.PiecePriority;
using ReaDM.Core.Rules;
using ReaDM.Core.Scanner;
using ReaDM.Core.Scheduling;
using ReaDM.Core.SoakHarness;
using ReaDM.Core.SwarmRecovery;
using ReaDM.Core.ToastPreferences;
using ReaDM.Core.VpnGuard;
using ReaDM.Core.Watchdog;

namespace ReaDM.Shell;

// TASK 0.98 v1.1 / AD-98-01 — TEST-MODE-ONLY per-obligation evidence anchors.
// One distinct, named, feature-exercising anchor for each of the 16 deferred
// soak obligations RES-82-01..RES-97-01 (RES-97-02 is EXCLUDED by owner decision).
//
// DISCLOSURE: every segment below either calls a REAL shipped pure Core evaluator
// with fixed injected UTC/model values, or calls one of the two shipped
// synchronous Shell smoke hooks into a disposable-profile JSON report. Nothing
// here starts a process, opens a socket, creates a timer/polling loop, mutates the
// production profile, or fabricates a pass: each Readback is derived from the
// actual return value / parsed report, and Passed is set only against a real
// expectation on that measured value.
public partial class MainWindow
{
    // Fixed injected clock shared by the pure-evaluator segments. Never DateTime.UtcNow.
    private static readonly DateTimeOffset SoakSegmentT0 =
        new(2026, 11, 23, 12, 0, 0, TimeSpan.Zero); // Monday, 12:00 UTC

    internal static IReadOnlyDictionary<string, SoakSegmentResult> RunAllSoakSegments(string runId)
    {
        var results = new Dictionary<string, SoakSegmentResult>(StringComparer.Ordinal);

        void Add(string resId, string anchor, Func<(string Readback, bool Passed)> body)
            => results[resId] = EvalSoakSegment(resId, anchor, body);

        // 1) F19 Smart Scheduler — ScheduleEvaluator.Resolve (Scheduling/ScheduleEvaluator.cs:62)
        Add("RES-82-01",
            "F19 Smart Scheduler: ReaDM.Core.Scheduling.ScheduleEvaluator.Resolve (Scheduling/ScheduleEvaluator.cs:62) -> ScheduleDocument/Windows membership + precedence",
            () =>
            {
                var doc = new ScheduleDocument
                {
                    MasterEnabled = true,
                    Windows =
                    {
                        new ScheduleWindow
                        {
                            Id = "peak", Name = "peak", Enabled = true, AllDay = true,
                            Days = new List<ScheduleDay> { ScheduleDay.Monday },
                            DownloadLimit = 104857600, UploadLimit = 0, MaxConcurrent = 3
                        },
                        new ScheduleWindow
                        {
                            Id = "fallthrough", Name = "fallthrough", Enabled = true, AllDay = true,
                            Days = new List<ScheduleDay> { ScheduleDay.Monday },
                            DownloadLimit = 52428800, UploadLimit = 0, MaxConcurrent = 0
                        }
                    }
                };
                var r = ScheduleEvaluator.Resolve(doc, SoakSegmentT0, TimeZoneInfo.Utc);
                var ids = string.Join("+", r.ActiveWindowIds);
                var readback = $"DownloadLimit={r.DownloadLimit};BindingDownloadId={r.BindingDownloadId};" +
                               $"UploadLimit={r.UploadLimit};MaxConcurrent={r.MaxConcurrent};Any={r.Any};" +
                               $"ActiveWindowIds=[{ids}]";
                var passed = r.DownloadLimit == 104857600 && r.BindingDownloadId == "peak"
                             && r.MaxConcurrent == 3 && r.Any && r.ActiveWindowIds.Count == 2;
                return (readback, passed);
            });

        // 2) F18 Rules Engine — RuleEvaluator.Evaluate (Rules/RuleEvaluator.cs:34)
        Add("RES-83-01",
            "F18 Rules Engine: ReaDM.Core.Rules.RuleEvaluator.Evaluate (Rules/RuleEvaluator.cs:34) -> frozen RuleSnapshot + first-match-wins decision + global-cap composition",
            () =>
            {
                var t = new TorrentFactSnapshot(
                    TorrentId: "t1", Status: "active", DerivedLifecycle: null,
                    IsSeeder: TriBool.False,
                    DownloadSpeedKnown: TriBool.Unknown, DownloadSpeed: 0,
                    UploadSpeedKnown: TriBool.Unknown, UploadSpeed: 0,
                    ProgressKnown: TriBool.Unknown, ProgressPercent: 0,
                    RatioKnown: TriBool.Unknown, Ratio: 0,
                    NumSeedersKnown: TriBool.Unknown, NumSeeders: 0,
                    NumConnectionsKnown: TriBool.Unknown, NumConnections: 0,
                    ErrorCodeKnown: TriBool.Unknown, ErrorCode: 0,
                    IsPrivate: TriBool.False, LaneId: null,
                    HoldReasonKnown: TriBool.Unknown, HoldReason: default,
                    CoreAsOf: SoakSegmentT0, RatioAsOf: SoakSegmentT0, PrivacyAsOf: SoakSegmentT0,
                    LaneAsOf: SoakSegmentT0, HoldReasonAsOf: SoakSegmentT0);
                var snapshot = new RuleSnapshot(
                    ImmutableArray.Create(t),
                    new EnvironmentFactSnapshot(0, 0, 0, TriBool.True),
                    SoakSegmentT0,
                    RuleSnapshotBuilder.DefaultMaxFactAge);
                var rule = new Rule(
                    "cap", "cap", true, 0,
                    new RuleScope(),
                    RuleWhen.All(new RulePredicate(RuleFact.Status, RuleOp.Eq, "active")),
                    new RuleThen(RuleAction.ContributeGlobalCap,
                        new Dictionary<string, string> { ["max-concurrent-downloads"] = "4" }));
                var ruleset = new Ruleset(1, true, false, new[] { rule });
                var result = RuleEvaluator.Evaluate(snapshot, ruleset, SoakSegmentT0);
                var d = result.Decisions.Length > 0 ? result.Decisions[0] : null;
                var hasCap = result.CapContributions.TryGetValue("max-concurrent-downloads", out var cap);
                var readback = $"DecisionCount={result.Decisions.Length};Reason={d?.Reason ?? "(none)"};" +
                               $"Action={d?.Action?.ToString() ?? "(none)"};RuleId={d?.RuleId ?? "(none)"};" +
                               $"CapContributions=[max-concurrent-downloads={(hasCap ? cap.ToString() : "(absent)")}]";
                var passed = result.Decisions.Length == 1 && d is not null
                             && d.Reason == "matched" && d.Action == RuleAction.ContributeGlobalCap
                             && hasCap && cap == 4;
                return (readback, passed);
            });

        // 3) F25 Watchdog — BrakeEvaluator.Evaluate (Watchdog/BrakeEvaluator.cs:68)
        Add("RES-84-01",
            "F25 Watchdog: ReaDM.Core.Watchdog.BrakeEvaluator.Evaluate (Watchdog/BrakeEvaluator.cs:68) -> connection-ladder Brake + -j contribution + journal kind",
            () =>
            {
                var snap = ResourceSnapshotBuilder.Build(
                    SoakSegmentT0, ResourceSnapshotBuilder.DefaultMaxFactAge, aggregateConnections: 500);
                // Pre-seeded brake-since makes the 10 s engage dwell genuinely satisfied.
                var state = new WatchdogDwellState(ConnBrakeSince: SoakSegmentT0.AddSeconds(-20));
                var result = BrakeEvaluator.Evaluate(snap, WatchdogConfig.Default, state, SoakSegmentT0);
                var hasJ = result.Contributions.TryGetValue(BrakeEvaluator.OptionConcurrent, out var j);
                var readback = $"Status={result.Status};Level={result.Level};ConnectionLevel={result.ConnectionLevel};" +
                               $"Reason={result.Reason};ConcurrentCap={(hasJ ? j.ToString() : "(absent)")};" +
                               $"JournalEventKind={result.JournalEventKind ?? "(none)"};Observed={result.ObservedConnections};Budget={result.Budget}";
                var passed = result.Level == BrakeLevel.Brake && hasJ && j == 2
                             && result.JournalEventKind == "watchdog.level_changed"
                             && result.Reason.StartsWith("connection_brake:", StringComparison.Ordinal);
                return (readback, passed);
            });

        // 4) F12 Health Score — HealthEvaluator.Evaluate (Health/HealthEvaluator.cs:22)
        Add("RES-86-01",
            "F12 Health Score: ReaDM.Core.Health.HealthEvaluator.Evaluate (Health/HealthEvaluator.cs:22) -> normalized weighted score + band + partial confidence + display score",
            () =>
            {
                var snap = HealthSnapshotBuilder.Build(
                    "t-orion", SoakSegmentT0, HealthSnapshotBuilder.DefaultMaxFactAge,
                    numSeeders: 20, connections: 100, downloadSpeed: 1024, uploadSpeed: 512,
                    completedLength: 50, totalLength: 100, status: "active", seeder: false,
                    engineRunning: TriBool.True);
                var cfg = HealthConfig.Default;
                var r = HealthEvaluator.Evaluate(snap, cfg, SoakSegmentT0);
                var readback = $"Score={r.Score};Band={r.Band};Confidence={r.Confidence};Reason={r.Reason};" +
                               $"DisplayScore={(r.DisplayScore?.ToString() ?? "null")};HasMeasuredScore={r.HasMeasuredScore};" +
                               $"UnknownFactors=[{string.Join("+", r.UnknownFactors)}]";
                var passed = r.HasMeasuredScore && r.DisplayScore == r.Score
                             && r.Band == HealthEvaluator.MapBand(r.Score, cfg)
                             && r.Confidence == Confidence.Partial && r.Reason == "partial_unknown"
                             && r.UnknownFactors.Count == 2;
                return (readback, passed);
            });

        // 5) F2 Self-Healing Swarm — SwarmRecoveryEvaluator.Evaluate (SwarmRecovery/SwarmRecoveryEvaluator.cs:12)
        Add("RES-88-01",
            "F2 Self-Healing Swarm: ReaDM.Core.SwarmRecovery.SwarmRecoveryEvaluator.Evaluate (SwarmRecovery/SwarmRecoveryEvaluator.cs:12) + MayAutoRecover (:93) + NextAction (:98) -> stall heuristic + privacy fail-safe",
            () =>
            {
                var snap = new StallSnapshot(
                    "t1", "active", 1000, 0, 0, 0, false, true, SoakSegmentT0);
                var state = new RecoveryProgressState(
                    1000, SoakSegmentT0.AddMinutes(-5), SoakSegmentT0.AddMinutes(-5), 0, null);
                var cfg = SwarmRecoveryConfig.Default;
                var e = SwarmRecoveryEvaluator.Evaluate(snap, cfg, state, SoakSegmentT0);
                var may = SwarmRecoveryEvaluator.MayAutoRecover(e, cfg);
                var next = SwarmRecoveryEvaluator.NextAction(state, cfg);
                var readback = $"CanDetermine={e.CanDetermine};IsStalled={e.IsStalled};Reason={e.Reason};" +
                               $"Privacy={e.Privacy};SubSignals=[{string.Join("+", e.SubSignals)}];" +
                               $"MayAutoRecover={may};NextAction={next}";
                // Privacy is Unknown from the pure Evaluate overload => MayAutoRecover MUST fail safe false.
                var passed = e.CanDetermine && e.IsStalled && e.Reason == "stall-heuristic-confirmed"
                             && e.SubSignals.Count == 2 && !may
                             && next == RecoveryAction.SubstituteTrackers;
                return (readback, passed);
            });

        // 6) F4 Swarm Balance — BalanceEvaluator.Evaluate (Balance/BalanceEvaluator.cs:61)
        Add("RES-85-01",
            "F4 Swarm Balance: ReaDM.Core.Balance.BalanceEvaluator.Evaluate (Balance/BalanceEvaluator.cs:61) -> Poor quality -> Restricted ladder + -j contribution + journal kind",
            () =>
            {
                var snap = BalanceSnapshotBuilder.Build(
                    SoakSegmentT0, BalanceSnapshotBuilder.DefaultMaxFactAge,
                    numSeeders: 1, connections: 100, uploadSpeed: 0, downloadSpeed: 1000,
                    activeTorrents: 5, engineRunning: TriBool.True);
                var state = new BalanceDwellState(PoorSince: SoakSegmentT0.AddSeconds(-20));
                var result = BalanceEvaluator.Evaluate(snap, BalanceConfig.Default, state, SoakSegmentT0);
                var hasJ = result.Contributions.TryGetValue(BalanceEvaluator.OptionConcurrent, out var j);
                var readback = $"Status={result.Status};Level={result.Level};Score={result.Score};" +
                               $"SeedRatio={result.SeedRatio};UploadBalance={result.UploadBalance};" +
                               $"Reason={result.Reason};ConcurrentCap={(hasJ ? j.ToString() : "(absent)")};" +
                               $"JournalEventKind={result.JournalEventKind ?? "(none)"}";
                var passed = result.Level == BalanceLevel.Restricted && result.Score == SwarmQuality.Poor
                             && hasJ && j == 1 && result.JournalEventKind == "balance.level_changed"
                             && result.Reason.StartsWith("poor:", StringComparison.Ordinal);
                return (readback, passed);
            });

        // 7) F6 Piece Prioritization — PiecePriorityEvaluator.Translate (PiecePriority/PiecePriorityEvaluator.cs:28)
        Add("RES-87-01",
            "F6 Piece Prioritization: ReaDM.Core.PiecePriority.PiecePriorityEvaluator.Translate (PiecePriority/PiecePriorityEvaluator.cs:28) + PercentToBytes (:15) -> exact bt-prioritize-piece value",
            () =>
            {
                var cfg = new PiecePriorityConfig(
                    Version: 1, MasterEnabled: true, DefaultMode: PieceMode.HeadTail,
                    HeadPercent: 2.0, TailPercent: 2.0, PercentMax: 25.0, PreviewDefault: false);
                const long fileSize = 1_000_000;
                var (head, tail, value, deferred) = PiecePriorityEvaluator.Translate(PieceMode.HeadTail, cfg, fileSize);
                var rare = PiecePriorityEvaluator.Translate(PieceMode.RarestFirst, cfg, fileSize);
                var readback = $"Value={value};HeadBytes={head};TailBytes={tail};SizeDeferred={deferred};" +
                               $"RarestFirstValue={rare.value ?? "(null)"};ConfigValid={cfg.IsValid};FileSize={fileSize}";
                var passed = cfg.IsValid && head == 20000 && tail == 20000 && !deferred
                             && value == "head=20000,tail=20000"
                             && rare.value == PieceApplyResult.NoPrioritizeValue;
                return (readback, passed);
            });

        // 8) F23 VPN Guard — VpnGuardEvaluator.Evaluate (VpnGuard/VpnGuardEvaluator.cs:10)
        Add("RES-89-01",
            "F23 VPN Guard: ReaDM.Core.VpnGuard.VpnGuardEvaluator.Evaluate (VpnGuard/VpnGuardEvaluator.cs:10) + MayPause (:29) + MayResume (:33) + FailSafe (:26) -> injected AdapterObservation",
            () =>
            {
                var obs = new AdapterObservation("vpn-adapter-01", IsUp: true,
                    EnumerationSucceeded: true, GuidMatches: true);
                var e = VpnGuardEvaluator.Evaluate(obs, SoakSegmentT0);
                var cfg = new VpnGuardConfig(1, true, Guid.NewGuid().ToString(), true, true);
                var mayPause = VpnGuardEvaluator.MayPause(e, cfg);
                var mayResume = VpnGuardEvaluator.MayResume(e, cfg);
                var failSafeUnknown = VpnGuardEvaluator.FailSafe(AdapterState.Unknown);
                var unknownObs = new AdapterObservation("enum-failed", true, false, true);
                var unknownEval = VpnGuardEvaluator.Evaluate(unknownObs, SoakSegmentT0);
                var readback = $"State={e.State};CanDetermine={e.CanDetermine};Reason={e.Reason};MayAct={e.MayAct};" +
                               $"ConfigValid={cfg.IsValid};MayPause={mayPause};MayResume={mayResume};" +
                               $"FailSafeUnknown={failSafeUnknown};EnumFailState={unknownEval.State}/Reason={unknownEval.Reason}";
                var passed = cfg.IsValid && e.State == AdapterState.Bound && e.CanDetermine
                             && e.Reason == "adapter-up-and-bound" && !mayPause && mayResume
                             && failSafeUnknown == AdapterState.Unbound
                             && unknownEval.State == AdapterState.Unknown && !unknownEval.CanDetermine;
                return (readback, passed);
            });

        // 9) F24 Antivirus Scanner — ScannerEvaluator (Scanner/ScannerEvaluator.cs:16/35/47/55)
        Add("RES-90-01",
            "F24 Antivirus Scanner: ReaDM.Core.Scanner.ScannerEvaluator.ValidateCommand (Scanner/ScannerEvaluator.cs:16) + Substitute (:35) + MapExitCode (:47) + ParseThreatNames (:55) -> allowlist/argument-injection validation",
            () =>
            {
                var ok = ScannerEvaluator.ValidateCommand("C:\\AV\\scan.exe {path}");
                var bad = ScannerEvaluator.ValidateCommand("scan.exe {path} & calc.exe");
                var mapped = ScannerEvaluator.MapExitCode(2);
                var names = ScannerEvaluator.ParseThreatNames("Threat detected: Trojan:Win32/Fso");
                var args = ScannerEvaluator.Substitute(ok, "C:\\downloads\\movie.mp4");
                var readback = $"ValidCommand={ok.Valid};Reason={ok.Reason};Tokens=[{string.Join("|", ok.Tokens)}];" +
                               $"Rejected={bad.Valid}/{bad.Reason};Exit2={mapped};" +
                               $"ThreatNames=[{string.Join(",", names)}];Args=[{string.Join("|", args)}]";
                var passed = ok.Valid && ok.Reason == "valid" && ok.Tokens.Count == 2
                             && !bad.Valid && bad.Reason == "forbidden-metacharacter"
                             && mapped == ScanResult.ThreatDetected && names.Count == 1
                             && args.Count == 2 && args[1].EndsWith("movie.mp4", StringComparison.OrdinalIgnoreCase);
                return (readback, passed);
            });

        // 10) F13 Variant Picker — HlsPlaylist.ParseMaster (Engine/HlsPlaylist.cs:55)
        Add("RES-91-01",
            "F13 Variant Picker: ReaDM.Core.Engine.HlsPlaylist.ParseMaster (Engine/HlsPlaylist.cs:55) + ParseAudioPlaylists (:33) + IsMaster (:30) -> in-memory HLS master playlist, no HTTP",
            () =>
            {
                const string m3u8 =
                    "#EXT-X-MEDIA:TYPE=AUDIO,GROUP-ID=\"aud\",URI=\"a.m3u8\",DEFAULT=YES\n" +
                    "#EXT-X-STREAM-INF:BANDWIDTH=1000000\nv.m3u8\n";
                var uri = new Uri("https://example.invalid/m.m3u8");
                var isMaster = HlsPlaylist.IsMaster(m3u8);
                var variants = HlsPlaylist.ParseMaster(m3u8, uri);
                var audios = HlsPlaylist.ParseAudioPlaylists(m3u8, uri);
                var readback = $"IsMaster={isMaster};Variants={variants.Count};" +
                               $"Variant0Bandwidth={variants[0].Bandwidth};Variant0Uri={variants[0].Uri};" +
                               $"AudioTracks={audios.Count};Audio0={audios[0]}";
                var passed = isMaster && variants.Count == 1 && variants[0].Bandwidth == 1000000
                             && audios.Count == 1 && audios[0].AbsoluteUri.EndsWith("/a.m3u8", StringComparison.Ordinal);
                return (readback, passed);
            });

        // 11) F14 Audio Extract — AudioFacts.ExtensionFor (AudioExtract/AudioExtractModel.cs:57)
        Add("RES-92-01",
            "F14 Audio Extract: ReaDM.Core.AudioExtract.AudioFacts.ExtensionFor (AudioExtract/AudioExtractModel.cs:57) + AudioExtractConfig.Validate (:21) -> pure format/target-extension resolution, no download",
            () =>
            {
                var mp3 = AudioFacts.ExtensionFor(AudioFormat.MP3);
                var m4a = AudioFacts.ExtensionFor(AudioFormat.M4A);
                var cfg = AudioExtractConfig.Default;
                var readback = $"MP3={mp3};M4A={m4a};DefaultFormat={cfg.DefaultFormat};ConfigValid={cfg.IsValid};" +
                               $"ValidateErrors={cfg.Validate().Count}";
                var passed = mp3 == AudioFacts.Mp3Extension && mp3 == ".mp3"
                             && m4a == AudioFacts.M4aExtension && m4a == ".m4a"
                             && cfg.DefaultFormat == AudioFormat.M4A && cfg.IsValid;
                return (readback, passed);
            });

        // 12) F15 DVR — DvrLiveProbe (DvrRecorder/DvrLiveProbe.cs:12/17/21)
        Add("RES-93-01",
            "F15 DVR: ReaDM.Core.DvrRecorder.DvrLiveProbe.IsLiveSnapshot (DvrRecorder/DvrLiveProbe.cs:12) + IsHlsUrl (:17) + IsDashUrl (:21) -> in-memory playlist classification, no HTTP",
            () =>
            {
                const string live = "#EXTM3U\n#EXT-X-MEDIA-SEQUENCE:5\nseg1.ts\n";
                var vod = live + "#EXT-X-ENDLIST\n";
                var isLive = DvrLiveProbe.IsLiveSnapshot(live);
                var isVod = DvrLiveProbe.IsLiveSnapshot(vod);
                var hls = DvrLiveProbe.IsHlsUrl("https://example.invalid/live.m3u8");
                var dash = DvrLiveProbe.IsDashUrl("https://example.invalid/live.mpd");
                var readback = $"LiveSnapshot={isLive};VodSnapshot={isVod};IsHlsUrl={hls};IsDashUrl={dash};" +
                               $"EmptyIsLive={DvrLiveProbe.IsLiveSnapshot("")}";
                var passed = isLive && !isVod && hls && dash && !DvrLiveProbe.IsLiveSnapshot("");
                return (readback, passed);
            });

        // 13) F22 Site Grabber — HtmlLinkExtractor.Extract (Grabber/HtmlLinkExtractor.cs:47)
        Add("RES-94-01",
            "F22 Site Grabber: ReaDM.Core.Grabber.HtmlLinkExtractor.Extract (Grabber/HtmlLinkExtractor.cs:47) -> pure in-memory HTML link/base resolution, no crawl/network",
            () =>
            {
                const string html =
                    "<html><base href=\"https://site.example.invalid/\">" +
                    "<a href=\"/a\">A</a><a href=\"/b\">B</a></html>";
                var links = HtmlLinkExtractor.Extract(html, new Uri("https://site.example.invalid/start"));
                var urls = string.Join(",", links.Links.Select(l => l.Url));
                var readback = $"LinkCount={links.Links.Count};BaseUrl={links.BaseUrl};Title={links.Title};Links=[{urls}]";
                var passed = links.Links.Count == 2
                             && string.Equals(links.BaseUrl, "https://site.example.invalid/", StringComparison.Ordinal)
                             && string.Equals(links.Links[0].Url, "https://site.example.invalid/a", StringComparison.Ordinal)
                             && string.Equals(links.Links[1].Url, "https://site.example.invalid/b", StringComparison.Ordinal);
                return (readback, passed);
            });

        // 14) F17 Toolbar — shipped synchronous hook (Shell/ToolbarResponsiveSmoke.cs:35)
        Add("RES-95-01",
            "F17 Toolbar: MainWindow.AutoSmokeToolbarReport (Shell/ToolbarResponsiveSmoke.cs:35) -> JSON DONE/SIZE_EVENT_FIRED/DENSITY_STATE_APPLIED",
            () =>
            {
                var window = ResolveSoakMainWindow();
                if (window is null)
                    return ("NO_SAFE_ANCHOR: no MainWindow instance available on Application.Current for the shipped toolbar hook", false);
                var path = SoakSegmentReportPath(runId, ".toolbar.json");
                window.AutoSmokeToolbarReport(path, 1100d, "compact");
                if (!File.Exists(path))
                    return ($"NO_SAFE_ANCHOR: toolbar hook did not write report at {path}", false);
                using var doc = JsonDocument.Parse(File.ReadAllText(path));
                var root = doc.RootElement;
                var done = SoakTryJsonInt(root, "DONE") == 1;
                var sizeFired = SoakTryJsonBool(root, "SIZE_EVENT_FIRED");
                var densityApplied = SoakTryJsonBool(root, "DENSITY_STATE_APPLIED");
                var err = SoakSegmentJsonString(root, "ERR");
                var readback = $"DONE={done};SIZE_EVENT_FIRED={sizeFired};DENSITY_STATE_APPLIED={densityApplied};" +
                               $"SIZE_COUNT_DELTA={SoakTryJsonInt(root, "SIZE_COUNT_DELTA_FROM_EVENT")};" +
                               $"LAYOUT_TIER={SoakSegmentJsonString(root, "LAYOUT_TIER_AT_INJECTED_WIDTH")};ERR={err}";
                return (readback, done && sizeFired && densityApplied);
            });

        // 15) F26 SpeedGraph — shipped synchronous hook (Shell/SpeedGraphSmoke.cs:33)
        Add("RES-96-01",
            "F26 SpeedGraph: MainWindow.AutoSmokeSpeedGraphReport (Shell/SpeedGraphSmoke.cs:33) -> JSON DONE/PARSE_OK/REAL_EVENT_DISPATCHED",
            () =>
            {
                var window = ResolveSoakMainWindow();
                if (window is null)
                    return ("NO_SAFE_ANCHOR: no MainWindow instance available on Application.Current for the shipped speed-graph hook", false);
                var path = SoakSegmentReportPath(runId, ".speedgraph.json");
                window.AutoSmokeSpeedGraphReport(path, 1572864d, "on");
                if (!File.Exists(path))
                    return ($"NO_SAFE_ANCHOR: speed-graph hook did not write report at {path}", false);
                using var doc = JsonDocument.Parse(File.ReadAllText(path));
                var root = doc.RootElement;
                var done = SoakTryJsonInt(root, "DONE") == 1;
                var parseOk = SoakTryJsonBool(root, "PARSE_OK");
                var realEvent = SoakTryJsonBool(root, "REAL_EVENT_DISPATCHED");
                var err = SoakSegmentJsonString(root, "ERR");
                var readback = $"DONE={done};PARSE_OK={parseOk};REAL_EVENT_DISPATCHED={realEvent};" +
                               $"PARSED_BPS={SoakTryJsonInt(root, "PARSED_BYTES_PER_SECOND")};" +
                               $"SAMPLE_DELTA={SoakTryJsonInt(root, "SAMPLE_COUNT_AFTER") - SoakTryJsonInt(root, "SAMPLE_COUNT_BEFORE")};ERR={err}";
                return (readback, done && parseOk && realEvent);
            });

        // 16) F27 Toast Preferences — ToastFacts.EnabledFor (ToastPreferences/ToastPreferencesModel.cs:59)
        // AutoSmokeToastReport is deliberately NOT called: it spawns a second process / closes the window.
        Add("RES-97-01",
            "F27 Toast Preferences: ReaDM.Core.ToastPreferences.ToastFacts.EnabledFor (ToastPreferences/ToastPreferencesModel.cs:59) -> pure per-event-type gating decision (delivered/suppressed)",
            () =>
            {
                var cfg = ToastNotificationConfig.Default;
                var completion = ToastFacts.EnabledFor(cfg, ToastEventType.Completion);
                var error = ToastFacts.EnabledFor(cfg, ToastEventType.Error);
                var warning = ToastFacts.EnabledFor(cfg, ToastEventType.Warning);
                static string Decision(bool enabled)
                    => (enabled ? "delivered:" : "suppressed:")
                       + (enabled ? ToastFacts.ReasonEnabled : ToastFacts.ReasonDisabled);
                var readback = $"Completion={Decision(completion)};Error={Decision(error)};Warning={Decision(warning)};" +
                               $"ConfigValid={cfg.IsValid};ShowCompletion={cfg.ShowCompletionToast};" +
                               $"ShowError={cfg.ShowErrorToast};ShowWarning={cfg.ShowWarningToast}";
                var passed = cfg.IsValid && completion && error && !warning && cfg.ShowCompletionToast
                             && cfg.ShowErrorToast && !cfg.ShowWarningToast;
                return (readback, passed);
            });

        return results;
    }

    // Every segment is wrapped here: a thrown exception is never allowed to
    // masquerade as a pass, and the readback records the exact failure type.
    private static SoakSegmentResult EvalSoakSegment(
        string resId, string anchorName, Func<(string Readback, bool Passed)> body)
    {
        try
        {
            var (readback, passed) = body();
            return new SoakSegmentResult(resId, anchorName, readback, passed, DateTimeOffset.UtcNow);
        }
        catch (Exception ex)
        {
            return new SoakSegmentResult(resId, anchorName,
                "EXCEPTION:" + ex.GetType().Name + ":" + ex.Message, false, DateTimeOffset.UtcNow);
        }
    }

    // The two shipped Shell smoke hooks are instance methods; this soak driver
    // is dispatched on the UI thread from App.OnStartup's ApplicationIdle work,
    // where Application.Current.MainWindow is the live MainWindow instance.
    private static MainWindow? ResolveSoakMainWindow()
    {
        var app = Application.Current;
        var window = app?.MainWindow as MainWindow;
        if (window is not null) return window;
        try { return app?.Windows.OfType<MainWindow>().FirstOrDefault(); }
        catch { return null; }
    }

    // Sibling-report placement under the caller's disposable ProfileRoot
    // (SoakSiblingPath-style). runId is sanitized before becoming a file name.
    private static string SoakSegmentReportPath(string runId, string suffix)
    {
        var safeRun = string.IsNullOrWhiteSpace(runId) ? "run" : runId;
        foreach (var c in Path.GetInvalidFileNameChars()) safeRun = safeRun.Replace(c, '_');
        var root = ProfileRoot.Root;
        try { Directory.CreateDirectory(root); } catch { }
        return Path.Combine(root, "soak-segment-" + safeRun + suffix);
    }

    private static string SoakSegmentJsonString(JsonElement root, string name)
        => root.TryGetProperty(name, out var v) && v.ValueKind == JsonValueKind.String
            ? v.GetString() ?? "" : "";
}
