using System;
using System.Collections.Generic;
using System.IO;
using System.Text.Json;
using ReaDM.Core.Journal;

namespace ReaDM.Core.Scheduling;

// TASK 0.82 (F19): versioned atomic store for the schedule document.
// Reuses the atomic temp + File.Replace (same volume) pattern from DownloadJournal
// and the monotonic Version discipline from ProfileStore (B13). Missing/corrupt
// file => empty, fully inert schedule, never throws (R-82-03/04).
public sealed class ScheduleStore
{
    private readonly string _path;
    private readonly TorrentJournal? _journal;
    private readonly object _gate = new();

    private static readonly JsonSerializerOptions JsonOpts = new()
    {
        PropertyNameCaseInsensitive = true,
        WriteIndented = true,
        Converters = { new System.Text.Json.Serialization.JsonStringEnumConverter() }
    };

    public ScheduleStore(string path, TorrentJournal? journal = null)
    { _path = path; _journal = journal; }

    public bool Exists => File.Exists(_path);

    // R-82-03/04: total; never throws. Corrupt/invalid => empty inert document.
    public ScheduleDocument Load()
    {
        lock (_gate)
        {
            if (!File.Exists(_path)) return new ScheduleDocument();
            try
            {
                var text = File.ReadAllText(_path);
                if (string.IsNullOrWhiteSpace(text)) return new ScheduleDocument();
                var doc = JsonSerializer.Deserialize<ScheduleDocument>(text, JsonOpts);
                if (doc is null) return Invalid("deserialized to null");
                if (doc.Windows is null) doc.Windows = new List<ScheduleWindow>();
                var errors = ScheduleValidator.Validate(doc);
                // Reject unrecoverable corruption; a newer version is inert but not "corrupt".
                foreach (var e in errors)
                {
                    if (e.LinterClass is "SCHEDULE_NULL" or "SCHEDULE_DUP_ID" or "SCHEDULE_BAD_TIME")
                        return Invalid(e.LinterClass);
                }
                return doc;
            }
            catch (Exception ex)
            {
                return Invalid(ex.GetType().Name);
            }
        }
    }

    // R-82-02: atomic versioned write; no partial file on failure.
    public bool TrySave(ScheduleDocument doc)
    {
        lock (_gate)
        {
            try
            {
                doc.Version = Math.Max(doc.Version, ScheduleDocument.CurrentVersion);
                var errors = ScheduleValidator.Validate(doc);
                if (errors.Count > 0) return false;
                var dir = Path.GetDirectoryName(_path);
                if (!string.IsNullOrEmpty(dir)) Directory.CreateDirectory(dir);
                var tmp = _path + "." + Guid.NewGuid().ToString("N") + ".tmp";
                var text = JsonSerializer.Serialize(doc, JsonOpts);
                File.WriteAllText(tmp, text);
                try
                {
                    if (File.Exists(_path)) File.Replace(tmp, _path, null);
                    else File.Move(tmp, _path);
                }
                catch
                {
                    if (File.Exists(tmp)) File.Delete(tmp);
                    throw;
                }
                return true;
            }
            catch (Exception ex)
            {
                _journal?.Append(JournalEvent.Create("schedule.invalid_store",
                    evidence: new { event_kind = "save_failed", reason = ex.GetType().Name, path_redacted = RedactPath(_path) }));
                return false;
            }
        }
    }

    private ScheduleDocument Invalid(string reason)
    {
        _journal?.Append(JournalEvent.Create("schedule.invalid_store",
            evidence: new { event_kind = "load_inert", reason, path_redacted = RedactPath(_path) }));
        return new ScheduleDocument { MasterEnabled = false, Windows = new List<ScheduleWindow>() };
    }

    // Redact any user-path-like content (B13 / R-82-61). The schedule store path
    // itself is profile-internal but is redacted to a basename for defence in depth.
    internal static string RedactPath(string path)
    {
        try { return JournalRedactor.Redact(Path.GetFileName(path)); }
        catch { return "[redacted]"; }
    }

    // Window names are user text and must be redacted before journal storage (R-82-61).
    internal static string RedactWindowName(string name) => JournalRedactor.Redact(name);
}
