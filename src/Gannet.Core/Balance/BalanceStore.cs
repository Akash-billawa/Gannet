using System;
using System.Collections.Generic;
using System.IO;
using System.Text.Json;
using Gannet.Core.Journal;
using Gannet.Core.Persistence;

namespace Gannet.Core.Balance;

// TASK 0.85 (§2.1 / R-85-01..04, 08): versioned atomic store. Reuses the
// WatchdogStore / ScheduleStore temp + File.Replace pattern. Missing, corrupt or
// newer-version documents are INERT + journal, never throwing and never silently
// clamping (R-85-07). Paths are redacted before journaling (G8).
public sealed class BalanceStore
{
    public const int CurrentVersion = 1;

    private static readonly JsonSerializerOptions JsonOpts = AtomicFile.JsonOptions;

    private readonly string _path;
    private readonly TorrentJournal? _journal;
    private readonly object _gate = new();

    public BalanceStore(string path, TorrentJournal? journal = null)
    { _path = path; _journal = journal; }

    public bool Exists => File.Exists(_path);

    public BalanceConfig Load()
    {
        lock (_gate)
        {
            if (!File.Exists(_path)) return BalanceConfig.Default;
            try
            {
                var text = File.ReadAllText(_path);
                if (string.IsNullOrWhiteSpace(text)) return Invalid("empty_document");
                var doc = JsonSerializer.Deserialize<BalanceConfig>(text, JsonOpts);
                if (doc is null) return Invalid("null_document");
                if (doc.Version > CurrentVersion) return Invalid("newer_version");
                var errors = Validate(doc);
                if (errors.Count > 0) return Invalid(string.Join(";", errors));
                return doc;
            }
            catch (Exception ex)
            {
                return Invalid(ex.GetType().Name);
            }
        }
    }

    public IReadOnlyList<string> Validate(BalanceConfig doc) => doc.Validate();

    public bool TrySave(BalanceConfig doc)
    {
        lock (_gate)
        {
            try
            {
                var toWrite = doc with { Version = Math.Max(doc.Version, CurrentVersion) };
                var errors = Validate(toWrite);
                if (errors.Count > 0)
                {
                    _journal?.Append(JournalEvent.Create("balance.invalid_store",
                        evidence: new { event_kind = "save_rejected", reason = string.Join(";", errors),
                            path_redacted = JournalRedactor.RedactPath(_path) }));
                    return false;
                }
                AtomicFile.WriteAllText(_path, JsonSerializer.Serialize(toWrite, JsonOpts));
                _journal?.Append(JournalEvent.Create("balance.config_changed",
                    evidence: new { event_kind = "saved", version = toWrite.Version,
                        path_redacted = JournalRedactor.RedactPath(_path) }));
                return true;
            }
            catch (Exception ex)
            {
                _journal?.Append(JournalEvent.Create("balance.invalid_store",
                    evidence: new { event_kind = "save_failed", reason = ex.GetType().Name,
                        path_redacted = JournalRedactor.RedactPath(_path) }));
                return false;
            }
        }
    }

    private BalanceConfig Invalid(string reason)
    {
        _journal?.Append(JournalEvent.Create("balance.invalid_store",
            evidence: new { event_kind = "load_inert", reason, path_redacted = JournalRedactor.RedactPath(_path) }));
        // Inert: master off, no contribution. Never a silent clamp.
        return BalanceConfig.Default with { MasterEnabled = false, Version = 0 };
    }
}
