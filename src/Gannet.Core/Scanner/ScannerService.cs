using System;
using System.Collections.Generic;
using System.Linq;
using Gannet.Core.Engine;
using Gannet.Core.Journal;
using Gannet.Core.PiecePriority;

namespace Gannet.Core.Scanner;

// A scan request published for the shipped host to execute (the Core never
// starts a process itself).
public sealed record ScanRequest(
    string TorrentId,
    string FilePath,
    ScannerType Scanner,
    string ExecutablePath,
    IReadOnlyList<string> Arguments,
    DateTimeOffset AtUtc);

// TASK 0.90 (F24, §4): Core-side Gate-routed actuator. NO C1 contributor, no
// GlobalApplier, no polling loop, no background bitfield/getPeers. Quarantine
// is a MOVE performed by the shipped host; the Core never deletes a file.
public sealed class ScannerService : IDisposable
{
    private readonly Func<DateTimeOffset> _clock;
    private readonly TorrentJournal? _journal;
    private readonly IPieceGateBudgetSource _budget;
    private readonly Func<string?> _defenderResolver;
    private ScannerConfig _config;
    private bool _disposed;

    private readonly HashSet<string> _approved = new(StringComparer.OrdinalIgnoreCase);
    private readonly Dictionary<string, ScanObservation> _latest =
        new(StringComparer.OrdinalIgnoreCase);

    public ScannerService(
        ScannerConfig config,
        IPieceGateBudgetSource? budget = null,
        Func<DateTimeOffset>? clock = null,
        TorrentJournal? journal = null,
        Func<string?>? defenderResolver = null)
    {
        _config = config;
        _budget = budget ?? new InMemoryPieceGateBudgetSource();
        _clock = clock ?? (() => DateTimeOffset.UtcNow);
        _journal = journal;
        _defenderResolver = defenderResolver ?? DefenderLocator.ResolveDefault;
    }

    public ScannerConfig Config => _config;
    public ScanObservation? LastObservation { get; private set; }
    public FileActionResult? LastActionResult { get; private set; }
    public int CompletionCount { get; private set; }
    public int ActionRequestCount { get; private set; }
    public int AppliedCount { get; private set; }
    public int BlockedCount { get; private set; }
    public int JournalEmissionCount { get; private set; }

    public event EventHandler<ScanRequest>? ScanRequested;
    public event EventHandler<FileActionResult>? ActionPublished;

    public bool IsApproved(string torrentId) => _approved.Contains(torrentId);

    // AD-90-03: explicit user opt-in records a per-torrent approval flag.
    public void RecordOptIn(string torrentId, DateTimeOffset? now = null)
    {
        if (_disposed || !_config.MasterEnabled) return;
        _approved.Add(torrentId);
        Journal("scanner.flag_changed", torrentId,
            new { flag = "QuarantineApproved", actor = "user", ts_utc = (now ?? _clock()).ToString("O") });
    }

    // Completion sets HoldReason.Scan (host-side) and publishes a scan request.
    public ScanRequest? OnCompletion(string torrentId, string filePath, DateTimeOffset? now = null)
    {
        if (_disposed || !_config.MasterEnabled || !_config.IsValid || !_config.ScanOnCompletion) return null;
        var ts = now ?? _clock();
        CompletionCount++;
        string executablePath;
        IReadOnlyList<string> args;
        if (_config.ScannerType == ScannerType.Defender)
        {
            var resolved = SafeResolveDefender();
            if (string.IsNullOrWhiteSpace(resolved))
            {
                Journal("scanner.scan_completed", torrentId,
                    new { result = "Error", reason = "defender-not-found" });
                return null;
            }
            executablePath = resolved;
            args = new[] { "-Scan", "-ScanType", "3", "-File", filePath };
        }
        else
        {
            var validation = ScannerEvaluator.ValidateCommand(_config.CustomCommandTemplate);
            if (!validation.Valid)
            {
                Journal("scanner.scan_completed", torrentId,
                    new { result = "Error", reason = validation.Reason });
                return null;
            }
            var substituted = ScannerEvaluator.Substitute(validation, filePath);
            if (substituted.Count == 0 || string.IsNullOrWhiteSpace(substituted[0]))
            {
                Journal("scanner.scan_completed", torrentId,
                    new { result = "Error", reason = "empty-command" });
                return null;
            }
            executablePath = substituted[0];
            args = substituted.Skip(1).ToArray();
        }
        Journal("scanner.scan_started", torrentId, new { path_redacted = JournalRedactor.RedactPath(filePath) });
        var request = new ScanRequest(torrentId, filePath, _config.ScannerType, executablePath, args, ts);
        ScanRequested?.Invoke(this, request);
        return request;
    }

    private string? SafeResolveDefender()
    {
        try { return _defenderResolver(); }
        catch { return null; }
    }

    // Real scan observation (exit code + parsed output) from the host.
    public ScanObservation RecordScanResult(ScanObservation observation, DateTimeOffset? now = null)
    {
        if (_disposed) return observation;
        LastObservation = observation;
        _latest[observation.TorrentId] = observation;
        Journal("scanner.scan_completed", observation.TorrentId, new
        {
            result = observation.Result.ToString(),
            exit_code = observation.ExitCode,
            threat_name_redacted = observation.ThreatNames.Count,
            path_redacted = JournalRedactor.RedactPath(observation.FilePath)
        });

        if (observation.Result == ScanResult.ThreatDetected
            && IsApproved(observation.TorrentId) && _config.AutoQuarantine)
        {
            RequestAction(FileAction.Quarantine, observation.TorrentId, observation.FilePath,
                TorrentAutonomyLevel.Automatic, now);
        }
        // Unknown/Error keeps the hold; no auto action (N2, §1.4).
        return observation;
    }

    // Every action is Gate-adjudicated (AD-90-03: opt-in then Automatic).
    public FileActionResult RequestAction(
        FileAction action,
        string torrentId,
        string sourcePath,
        TorrentAutonomyLevel autonomy,
        DateTimeOffset? now = null)
    {
        var ts = now ?? _clock();
        if (_disposed || !_config.MasterEnabled || !_config.IsValid)
        {
            var inert = new FileActionResult(action, torrentId, false, "master-off-or-invalid",
                sourcePath, "", IsApproved(torrentId), ScannerFacts.HonestLimitsDisclosure, ts);
            LastActionResult = inert;
            return inert;
        }
        ActionRequestCount++;
        var gate = new TorrentActionGatePolicy();
        var decision = gate.Evaluate(autonomy, false, false, ts,
            _budget.LastActionUtc("scanner:all"), _budget.ActionsToday("scanner:all"),
            _budget.RecentFlaps("scanner:all"));
        var applied = decision.Allowed;
        var result = new FileActionResult(action, torrentId, applied, decision.Reason,
            sourcePath, "", IsApproved(torrentId), ScannerFacts.HonestLimitsDisclosure, ts);
        LastActionResult = result;

        Journal(!decision.Allowed ? "scanner.quarantine_requested" :
            action == FileAction.Quarantine ? "scanner.quarantine_completed" : "scanner.restore_completed",
            torrentId, new
            {
                action = action.ToString(), gate_verdict = decision.Reason,
                path_redacted = JournalRedactor.RedactPath(sourcePath), recorded_opt_in = result.RecordedOptIn
            });

        if (applied)
        {
            AppliedCount++;
            _budget.RecordAction("scanner:all", ts);
            ActionPublished?.Invoke(this, result);
        }
        else BlockedCount++;
        return result;
    }

    public void ApplyConfigNow(ScannerConfig config)
    {
        if (_disposed || config == _config) return;
        _config = config;
        Journal("scanner.config_changed", "scanner:all", new { event_kind = "config_set", valid = config.IsValid });
    }

    // §9 debounce for config edits.
    public const int ConfigDebounceMs = 250;
    private ScannerConfig? _pendingConfig;
    private DateTimeOffset _pendingAt;

    public void SetConfig(ScannerConfig config, DateTimeOffset? now = null)
    {
        if (_disposed) return;
        _pendingConfig = config;
        _pendingAt = now ?? _clock();
    }

    public bool Settle(DateTimeOffset? now = null)
    {
        if (_disposed || _pendingConfig is null) return false;
        var ts = now ?? _clock();
        if ((ts - _pendingAt).TotalMilliseconds < ConfigDebounceMs) return false;
        var settled = _pendingConfig;
        _pendingConfig = null;
        if (settled == _config) return false;
        _config = settled;
        Journal("scanner.config_changed", "scanner:all", new { event_kind = "config_set", valid = settled.IsValid });
        return true;
    }

    private void Journal(string kind, string torrentId, object evidence)
    {
        _journal?.Append(JournalEvent.Create(kind, torrentId: torrentId, actor: "system", evidence: evidence));
        JournalEmissionCount++;
    }

    public void Dispose()
    {
        if (_disposed) return;
        _disposed = true;
        _latest.Clear();
        _approved.Clear();
        LastObservation = null;
        LastActionResult = null;
        ScanRequested = null;
        ActionPublished = null;
    }
}
