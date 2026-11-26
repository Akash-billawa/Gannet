using System;
using System.IO;
using System.Text.Json;
using ReaDM.Core.Journal;

namespace ReaDM.Core.SoakHarness;

// TASK 0.98 (F28): versioned atomic store for soak config. Soak state itself is
// confined to the disposable profile path — no persistent state outside it.
public sealed class SoakStore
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

    public SoakStore(string path, TorrentJournal? journal = null)
    { _path = path; _journal = journal; }

    public bool Exists => File.Exists(_path);

    public SoakConfig Load()
    {
        lock (_gate)
        {
            if (!File.Exists(_path)) return SoakConfig.Default;
            try
            {
                var text = File.ReadAllText(_path);
                if (string.IsNullOrWhiteSpace(text)) return Invalid("empty_document");
                var doc = JsonSerializer.Deserialize<SoakConfig>(text, JsonOpts);
                if (doc is null) return Invalid("null_document");
                if (doc.Version > CurrentVersion) return Invalid("newer_version");
                if (doc.Validate().Count > 0) return Invalid("invalid_config");
                return doc;
            }
            catch (Exception ex) { return Invalid(ex.GetType().Name); }
        }
    }

    public bool TrySave(SoakConfig doc)
    {
        lock (_gate)
        {
            try
            {
                var toWrite = doc with { Version = Math.Max(doc.Version, CurrentVersion) };
                if (toWrite.Validate().Count > 0)
                {
                    _journal?.Append(JournalEvent.Create("soak.invalid_store",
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
                _journal?.Append(JournalEvent.Create("soak.config_changed",
                    evidence: new { event_kind = "saved", version = toWrite.Version }));
                return true;
            }
            catch (Exception ex)
            {
                _journal?.Append(JournalEvent.Create("soak.invalid_store",
                    evidence: new { event_kind = "save_failed", reason = ex.GetType().Name }));
                return false;
            }
        }
    }

    private SoakConfig Invalid(string reason)
    {
        _journal?.Append(JournalEvent.Create("soak.invalid_store",
            evidence: new { event_kind = "load_inert", reason }));
        return SoakConfig.Default with { MasterEnabled = false, Version = 0 };
    }
}
