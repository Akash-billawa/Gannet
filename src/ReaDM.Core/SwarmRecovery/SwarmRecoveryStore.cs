using System;
using System.Collections.Generic;
using System.IO;
using System.Text.Json;
using ReaDM.Core.Journal;

namespace ReaDM.Core.SwarmRecovery;

// TASK 0.88 (F2, §2.1 / R-88-03/04/05): versioned atomic store. Missing, corrupt
// or newer-version documents are INERT + journal, never throwing and never
// silently clamping. Reuses the HealthStore / PiecePriorityStore pattern.
public sealed class SwarmRecoveryStore
{
    public const int CurrentVersion = 1;

    private static readonly JsonSerializerOptions JsonOpts = new()
    {
        WriteIndented = true,
        PropertyNameCaseInsensitive = true
    };

    private readonly string _path;
    private readonly TorrentJournal? _journal;
    private readonly object _gate = new();

    public SwarmRecoveryStore(string path, TorrentJournal? journal = null)
    { _path = path; _journal = journal; }

    public bool Exists => File.Exists(_path);

    public SwarmRecoveryConfig Load()
    {
        lock (_gate)
        {
            if (!File.Exists(_path)) return SwarmRecoveryConfig.Default;
            try
            {
                var text = File.ReadAllText(_path);
                if (string.IsNullOrWhiteSpace(text)) return Invalid("empty_document");
                var doc = JsonSerializer.Deserialize<SwarmRecoveryConfig>(text, JsonOpts);
                if (doc is null) return Invalid("null_document");
                if (doc.Version > CurrentVersion) return Invalid("newer_version");
                var errors = doc.Validate();
                if (errors.Count > 0) return Invalid(string.Join(";", errors));
                return doc;
            }
            catch (Exception ex) { return Invalid(ex.GetType().Name); }
        }
    }

    public bool TrySave(SwarmRecoveryConfig doc)
    {
        lock (_gate)
        {
            try
            {
                var toWrite = doc with { Version = Math.Max(doc.Version, CurrentVersion) };
                var errors = toWrite.Validate();
                if (errors.Count > 0)
                {
                    _journal?.Append(JournalEvent.Create("swarm.invalid_store",
                        evidence: new { event_kind = "save_rejected", reason = string.Join(";", errors),
                            path_redacted = RedactPath(_path) }));
                    return false;
                }
                var dir = Path.GetDirectoryName(_path);
                if (!string.IsNullOrEmpty(dir)) Directory.CreateDirectory(dir);
                var tmp = _path + "." + Guid.NewGuid().ToString("N") + ".tmp";
                File.WriteAllText(tmp, JsonSerializer.Serialize(toWrite, JsonOpts));
                try
                {
                    if (File.Exists(_path)) File.Replace(tmp, _path, null);
                    else File.Move(tmp, _path);
                }
                catch { if (File.Exists(tmp)) File.Delete(tmp); throw; }
                _journal?.Append(JournalEvent.Create("swarm.config_changed",
                    evidence: new { event_kind = "saved", version = toWrite.Version,
                        path_redacted = RedactPath(_path) }));
                return true;
            }
            catch (Exception ex)
            {
                _journal?.Append(JournalEvent.Create("swarm.invalid_store",
                    evidence: new { event_kind = "save_failed", reason = ex.GetType().Name,
                        path_redacted = RedactPath(_path) }));
                return false;
            }
        }
    }

    private SwarmRecoveryConfig Invalid(string reason)
    {
        _journal?.Append(JournalEvent.Create("swarm.invalid_store",
            evidence: new { event_kind = "load_inert", reason, path_redacted = RedactPath(_path) }));
        return SwarmRecoveryConfig.Default with { MasterEnabled = false, Version = 0 };
    }

    internal static string RedactPath(string path)
    {
        try { return JournalRedactor.Redact(Path.GetFileName(path)); }
        catch { return "[redacted]"; }
    }
}
