using System;
using System.Collections.Generic;
using System.IO;
using System.Text.Json;
using ReaDM.Core.Journal;

namespace ReaDM.Core.Watchdog;

// TASK 0.84 (F25, §2.1 / R-84-01..08): versioned atomic store. Reuses the
// ScheduleStore (0.82) / RuleStore (0.83) temp + File.Replace pattern. Missing,
// corrupt or newer-version documents are INERT + journal, never throwing and
// never silently clamping (R-84-07). Paths are redacted before journaling (G8).
public sealed class WatchdogStore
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

    public WatchdogStore(string path, TorrentJournal? journal = null)
    { _path = path; _journal = journal; }

    public bool Exists => File.Exists(_path);

    public WatchdogConfig Load()
    {
        lock (_gate)
        {
            if (!File.Exists(_path)) return WatchdogConfig.Default;
            try
            {
                var text = File.ReadAllText(_path);
                if (string.IsNullOrWhiteSpace(text)) return Invalid("empty_document");
                var doc = JsonSerializer.Deserialize<WatchdogConfig>(text, JsonOpts);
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

    public IReadOnlyList<string> Validate(WatchdogConfig doc) => doc.Validate();

    public bool TrySave(WatchdogConfig doc)
    {
        lock (_gate)
        {
            try
            {
                var toWrite = doc with { Version = Math.Max(doc.Version, CurrentVersion) };
                var errors = Validate(toWrite);
                if (errors.Count > 0)
                {
                    _journal?.Append(JournalEvent.Create("watchdog.invalid_store",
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
                _journal?.Append(JournalEvent.Create("watchdog.config_changed",
                    evidence: new { event_kind = "saved", version = toWrite.Version,
                        path_redacted = RedactPath(_path) }));
                return true;
            }
            catch (Exception ex)
            {
                _journal?.Append(JournalEvent.Create("watchdog.invalid_store",
                    evidence: new { event_kind = "save_failed", reason = ex.GetType().Name,
                        path_redacted = RedactPath(_path) }));
                return false;
            }
        }
    }

    private WatchdogConfig Invalid(string reason)
    {
        _journal?.Append(JournalEvent.Create("watchdog.invalid_store",
            evidence: new { event_kind = "load_inert", reason, path_redacted = RedactPath(_path) }));
        // Inert: master off, no contribution, no brake. Never a silent clamp.
        return WatchdogConfig.Default with { MasterEnabled = false, Version = 0 };
    }

    // Redact any user-path-like content to a basename for defence in depth (B18/G8).
    internal static string RedactPath(string path)
    {
        try { return JournalRedactor.Redact(Path.GetFileName(path)); }
        catch { return "[redacted]"; }
    }
}
