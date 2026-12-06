using System.Text.Json;

namespace Gannet.Core.Journal;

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

        // Unique scratch name: two writers of the same journal (a superseded run
        // finishing its final flush, or another process restoring the same list)
        // must never collide on one fixed ".tmp" path.
        var tmp = _path + "." + Guid.NewGuid().ToString("N") + ".tmp";
        try
        {
            using (var stream = new FileStream(tmp, FileMode.Create, FileAccess.Write, FileShare.None))
            {
                JsonSerializer.Serialize(stream, data, JsonOptions);
            }
            Publish(tmp);
            _lastFlush = DateTime.UtcNow;
        }
        catch
        {
            try { if (File.Exists(tmp)) File.Delete(tmp); } catch { }
            throw;
        }
    }

    // A virus scanner, indexer, or backup agent can briefly open the journal
    // without delete sharing, which makes File.Replace fail with "Unable to
    // remove the file to be replaced". A checkpoint should never abort a
    // download that is otherwise healthy, so retry the swap with a short
    // exponential backoff before surfacing the error.
    private void Publish(string tmp)
    {
        var delayMs = 25;
        for (var attempt = 1; ; attempt++)
        {
            try
            {
                if (File.Exists(_path)) File.Replace(tmp, _path, null);
                else File.Move(tmp, _path);
                return;
            }
            catch (IOException) when (attempt < 180)
            {
                // The swap may have completed before the exception surfaced.
                // A scanner/indexer can hold the file far longer under CPU
                // contention, so keep a generous bounded budget.
                if (!File.Exists(tmp)) return;
                Thread.Sleep(delayMs);
                delayMs = Math.Min(delayMs * 2, 500);
            }
        }
    }
}
