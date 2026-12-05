using System;
using System.IO;
using System.Text.Json;
using Gannet.Core.Journal;
using Gannet.Core.Persistence;

namespace Gannet.Core.VpnGuard;

// TASK 0.89 (F23, R-89-03/04/05/07): versioned atomic store. Missing, corrupt
// or newer-version documents are INERT + journal, never throwing and never
// silently clamping. Reuses the HealthStore / SwarmRecoveryStore pattern.
public sealed class VpnGuardStore
{
    public const int CurrentVersion = 1;

    private static readonly JsonSerializerOptions JsonOpts = AtomicFile.JsonOptions;

    private readonly string _path;
    private readonly TorrentJournal? _journal;
    private readonly object _gate = new();

    public VpnGuardStore(string path, TorrentJournal? journal = null)
    { _path = path; _journal = journal; }

    public bool Exists => File.Exists(_path);

    public VpnGuardConfig Load()
    {
        lock (_gate)
        {
            if (!File.Exists(_path)) return VpnGuardConfig.Default;
            try
            {
                var text = File.ReadAllText(_path);
                if (string.IsNullOrWhiteSpace(text)) return Invalid("empty_document");
                var doc = JsonSerializer.Deserialize<VpnGuardConfig>(text, JsonOpts);
                if (doc is null) return Invalid("null_document");
                if (doc.Version > CurrentVersion) return Invalid("newer_version");
                var errors = doc.Validate();
                if (errors.Count > 0) return Invalid(string.Join(";", errors));
                return doc;
            }
            catch (Exception ex) { return Invalid(ex.GetType().Name); }
        }
    }

    public bool TrySave(VpnGuardConfig doc)
    {
        lock (_gate)
        {
            try
            {
                var toWrite = doc with { Version = Math.Max(doc.Version, CurrentVersion) };
                var errors = toWrite.Validate();
                if (errors.Count > 0)
                {
                    _journal?.Append(JournalEvent.Create("vpn.invalid_store",
                        evidence: new { event_kind = "save_rejected", reason = string.Join(";", errors),
                            path_redacted = JournalRedactor.RedactPath(_path) }));
                    return false;
                }
                AtomicFile.WriteAllText(_path, JsonSerializer.Serialize(toWrite, JsonOpts));
                _journal?.Append(JournalEvent.Create("vpn.config_changed",
                    evidence: new { event_kind = "saved", version = toWrite.Version,
                        path_redacted = JournalRedactor.RedactPath(_path) }));
                return true;
            }
            catch (Exception ex)
            {
                _journal?.Append(JournalEvent.Create("vpn.invalid_store",
                    evidence: new { event_kind = "save_failed", reason = ex.GetType().Name,
                        path_redacted = JournalRedactor.RedactPath(_path) }));
                return false;
            }
        }
    }

    private VpnGuardConfig Invalid(string reason)
    {
        _journal?.Append(JournalEvent.Create("vpn.invalid_store",
            evidence: new { event_kind = "load_inert", reason, path_redacted = JournalRedactor.RedactPath(_path) }));
        return VpnGuardConfig.Default with { MasterEnabled = false, Version = 0 };
    }
}
