using System.Text.Json;

namespace ReaDM.Core.Journal;

public sealed class DownloadJournal
{
    private static readonly JsonSerializerOptions JsonOptions = new() { WriteIndented = false };

    private readonly string _path;
    private readonly object _gate = new();
    private DateTime _lastFlush;
    private readonly TimeSpan _interval;

    public DownloadJournal(string path, TimeSpan? flushInterval = null)
    {
        _path = path;
        _interval = flushInterval ?? TimeSpan.FromSeconds(15);
        _lastFlush = DateTime.MinValue;
    }

    public string Path => _path;

    public void Save(Models.DownloadJournalData data)
    {
        lock (_gate) { SaveCore(data); }
    }

    public bool TrySaveThrottled(Models.DownloadJournalData data)
    {
        var now = DateTime.UtcNow;
        lock (_gate)
        {
            if (now - _lastFlush < _interval) return false;
            SaveCore(data);
            return true;
        }
    }

    public Models.DownloadJournalData? Load()
    {
        if (!File.Exists(_path)) return null;
        try
        {
            using var stream = File.OpenRead(_path);
            return JsonSerializer.Deserialize<Models.DownloadJournalData>(stream, JsonOptions);
        }
        catch (JsonException)
        {
            return null;
        }
    }

    private void SaveCore(Models.DownloadJournalData data)
    {
        data.SavedAt = DateTime.UtcNow;
        var dir = System.IO.Path.GetDirectoryName(_path);
        if (!string.IsNullOrEmpty(dir)) Directory.CreateDirectory(dir);

        var tmp = _path + ".tmp";
        using (var stream = new FileStream(tmp, FileMode.Create, FileAccess.Write, FileShare.None))
        {
            JsonSerializer.Serialize(stream, data, JsonOptions);
        }
        if (File.Exists(_path))
        {
            File.Replace(tmp, _path, null);
        }
        else
        {
            File.Move(tmp, _path);
        }
        _lastFlush = DateTime.UtcNow;
    }
}
