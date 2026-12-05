using System;
using System.Collections.Generic;
using System.Linq;
using System.Text.Json;
using Gannet.Core.Journal;
using Gannet.Core.Linter;

namespace Gannet.Core.Settings;

// TASK 0.79 (F9 / R7): import validates schema first (P-79-07), then runs the
// Linter against the profile-as-context. Block finding rejects; Warn is surfaced
// for the caller to prompt. Imported profiles are stored source=import.
public sealed record ImportResult(bool Accepted, Profile? Profile, IReadOnlyList<string> BlockFindings,
    IReadOnlyList<string> WarnFindings, string? Error);

public sealed class ProfileImporter
{
    private readonly ProfileValidator _validator = new();
    private readonly TorrentJournal _journal;
    private readonly ProfileStore? _store;

    public ProfileImporter(TorrentJournal journal, ProfileStore? store = null)
    { _journal = journal; _store = store; }

    public ImportResult Import(string json, DateTimeOffset now, bool acceptWarnings = false)
    {
        var v = _validator.Validate(json);
        if (!v.Valid) return new ImportResult(false, null, Array.Empty<string>(), Array.Empty<string>(), v.Error);

        var profile = _validator.ToProfile(json)!;

        // Profile-as-Linter-context: feed values as engine + override options so
        // the known traps (remove-control-file, rpc-listen-all, bt-tracker-interval)
        // are detected by the existing F10 rules.
        var opts = new Dictionary<string, string>(profile.Values, StringComparer.Ordinal);
        var ctx = new LinterContext
        {
            EngineOptions = opts,
            GlobalOptions = opts,
            OverrideValues = opts,
            Now = now
        };
        var executor = new LinterExecutor(new LinterRegistry(), _journal);
        var findings = executor.Run(ctx);
        var blocks = findings.Where(f => f.Severity == LinterSeverity.Block).Select(f => f.RuleId).ToList();
        var warns = findings.Where(f => f.Severity == LinterSeverity.Warn).Select(f => f.RuleId)
            .Concat(v.Warnings).ToList();

        if (blocks.Count > 0)
        {
            Journal("settings.profile_imported", new { profile_id = profile.Id, status = "rejected",
                linter_findings = blocks });
            return new ImportResult(false, null, blocks, warns, null);
        }
        if (warns.Count > 0 && !acceptWarnings)
        {
            Journal("settings.profile_imported", new { profile_id = profile.Id, status = "needs_warning_ack",
                linter_findings = warns });
            return new ImportResult(false, null, blocks, warns, "warnings require acceptance");
        }

        // Store the accepted profile (when wired to a store) before journaling.
        _store?.Upsert(profile, now);
        Journal("settings.profile_imported", new { profile_id = profile.Id, status = "accepted",
            linter_findings = blocks.Concat(warns).ToList(), warnings_accepted = acceptWarnings });
        return new ImportResult(true, profile, blocks, warns, null);
    }

    private void Journal(string kind, object evidence)
        => _journal.Append(JournalEvent.Create(kind, evidence: evidence));
}
