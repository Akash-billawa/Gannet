using System;
using System.IO;
using System.Text.Json;
using Gannet.Core.Journal;
using Gannet.Core.Persistence;

namespace Gannet.Core.DvrRecorder;

// TASK 0.93 (F15, R-93-03/04/05/07): versioned atomic store for global config.
// Per-capture state reuses journal + existing Dash*Id fields — no new schema.
public sealed class DvrStore
{
    public const int CurrentVersion = 1;

    private static readonly JsonSerializerOptions JsonOpts = AtomicFile.JsonOptions;

    private readonly string _path;
    private readonly TorrentJournal? _journal;
    private readonly object _gate = new();

    public DvrStore(string path, TorrentJournal? journal = null)
    { _path = path; _journal = journal; }

    public bool Exists => File.Exists(_path);

    public DvrRecorderConfig Load()
    {
        lock (_gate)
        {
            if (!File.Exists(_path)) return DvrRecorderConfig.Default;
            try
            {
                var text = File.ReadAllText(_path);
                if (string.IsNullOrWhiteSpace(text)) return Invalid("empty_document");
                var doc = JsonSerializer.Deserialize<DvrRecorderConfig>(text, JsonOpts);
                if (doc is null) return Invalid("null_document");
                if (doc.Version > CurrentVersion) return Invalid("newer_version");
                if (doc.Validate().Count > 0) return Invalid("invalid_config");
                return doc;
            }
            catch (Exception ex) { return Invalid(ex.GetType().Name); }
        }
    }

    public bool TrySave(DvrRecorderConfig doc)
    {
        lock (_gate)
        {
            try
            {
                var toWrite = doc with { Version = Math.Max(doc.Version, CurrentVersion) };
                if (toWrite.Validate().Count > 0)
                {
                    _journal?.Append(JournalEvent.Create("dvr.invalid_store",
                        evidence: new { event_kind = "save_rejected" }));
                    return false;
                }
                AtomicFile.WriteAllText(_path, JsonSerializer.Serialize(toWrite, JsonOpts));
                _journal?.Append(JournalEvent.Create("dvr.config_changed",
                    evidence: new { event_kind = "saved", version = toWrite.Version }));
                return true;
            }
            catch (Exception ex)
            {
                _journal?.Append(JournalEvent.Create("dvr.invalid_store",
                    evidence: new { event_kind = "save_failed", reason = ex.GetType().Name }));
                return false;
            }
        }
    }

    private DvrRecorderConfig Invalid(string reason)
    {
        _journal?.Append(JournalEvent.Create("dvr.invalid_store",
            evidence: new { event_kind = "load_inert", reason }));
        return DvrRecorderConfig.Default with { MasterEnabled = false, Version = 0 };
    }
}
