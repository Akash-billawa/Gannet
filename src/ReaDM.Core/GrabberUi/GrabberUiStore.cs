using System;
using System.IO;
using System.Text.Json;
using ReaDM.Core.Journal;

namespace ReaDM.Core.GrabberUi;

// TASK 0.94 (F22, R-94-03/04/05/07): versioned atomic store for global config.
// Per-crawl state reuses the shipped GrabberProjectStore — no new schema.
public sealed class GrabberUiStore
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

    public GrabberUiStore(string path, TorrentJournal? journal = null)
    { _path = path; _journal = journal; }

    public bool Exists => File.Exists(_path);

    public GrabberCrawlerConfig Load()
    {
        lock (_gate)
        {
            if (!File.Exists(_path)) return GrabberCrawlerConfig.Default;
            try
            {
                var text = File.ReadAllText(_path);
                if (string.IsNullOrWhiteSpace(text)) return Invalid("empty_document");
                var doc = JsonSerializer.Deserialize<GrabberCrawlerConfig>(text, JsonOpts);
                if (doc is null) return Invalid("null_document");
                if (doc.Version > CurrentVersion) return Invalid("newer_version");
                if (doc.Validate().Count > 0) return Invalid("invalid_config");
                return doc;
            }
            catch (Exception ex) { return Invalid(ex.GetType().Name); }
        }
    }

    public bool TrySave(GrabberCrawlerConfig doc)
    {
        lock (_gate)
        {
            try
            {
                var toWrite = doc with { Version = Math.Max(doc.Version, CurrentVersion) };
                if (toWrite.Validate().Count > 0)
                {
                    _journal?.Append(JournalEvent.Create("grabber.invalid_store",
                        evidence: new { event_kind = "save_rejected" }));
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
                _journal?.Append(JournalEvent.Create("grabber.config_changed",
                    evidence: new { event_kind = "saved", version = toWrite.Version }));
                return true;
            }
            catch (Exception ex)
            {
                _journal?.Append(JournalEvent.Create("grabber.invalid_store",
                    evidence: new { event_kind = "save_failed", reason = ex.GetType().Name }));
                return false;
            }
        }
    }

    private GrabberCrawlerConfig Invalid(string reason)
    {
        _journal?.Append(JournalEvent.Create("grabber.invalid_store",
            evidence: new { event_kind = "load_inert", reason }));
        return GrabberCrawlerConfig.Default with { MasterEnabled = false, Version = 0 };
    }
}
