using System.Text;
using System.Text.Json;

namespace Gannet.Core.Diagnostics.CrashReporting;

/// <summary>
/// Thread-safe, bounded JSON-lines breadcrumb journal for persistence across
/// crashes or restarts. I/O failures are swallowed so logging never breaks the app.
/// </summary>
public sealed class CrashBreadcrumbJournal
{
    private static readonly UTF8Encoding Utf8NoBom = new(encoderShouldEmitUTF8Identifier: false);
    private static readonly JsonSerializerOptions LineJsonOptions = new(CrashReportJson.Options)
    {
        WriteIndented = false
    };

    private readonly object _gate = new();
    private readonly string _path;
    private readonly string _directory;
    private readonly int _maxLines;
    private readonly int _capacity;
    private readonly CrashBreadcrumbBuffer _buffer;
    private int _lineCount;

    public CrashBreadcrumbJournal(
        string path,
        int maxLines = 200,
        int capacity = CrashBreadcrumbBuffer.DefaultCapacity)
    {
        _maxLines = Math.Clamp(maxLines, 1, 10_000);
        _capacity = Math.Clamp(capacity, 1, 500);
        _buffer = new CrashBreadcrumbBuffer(_capacity);

        try
        {
            _path = string.IsNullOrWhiteSpace(path) ? "" : Path.GetFullPath(path);
            _directory = string.IsNullOrEmpty(_path) ? "" : Path.GetDirectoryName(_path) ?? "";
            if (!string.IsNullOrEmpty(_directory))
                Directory.CreateDirectory(_directory);
        }
        catch
        {
            _path = "";
            _directory = "";
        }

        LoadInitialIntoBuffer();
    }

    public int Count
    {
        get
        {
            lock (_gate) return _buffer.Snapshot().Count;
        }
    }

    public void Add(string category, string message)
    {
        if (string.IsNullOrWhiteSpace(message)) return;

        lock (_gate)
        {
            var redactedCategory = CrashRedactor.Redact(category);
            _buffer.Add(redactedCategory, message);
            var snapshot = _buffer.Snapshot();
            if (snapshot.Count == 0) return;

            var entry = snapshot[^1];
            AppendEntryCore(entry);
        }
    }

    public IReadOnlyList<CrashBreadcrumb> Snapshot()
    {
        lock (_gate) return _buffer.Snapshot();
    }

    public IReadOnlyList<CrashBreadcrumb> LoadRecent(int max = 50)
    {
        if (max <= 0) return Array.Empty<CrashBreadcrumb>();

        lock (_gate)
        {
            return ReadEntriesCore(max, out _);
        }
    }

    public void Clear()
    {
        lock (_gate)
        {
            _buffer.Clear();
            _lineCount = 0;

            try
            {
                if (!string.IsNullOrEmpty(_path) && File.Exists(_path))
                    File.Delete(_path);
            }
            catch
            {
            }
        }
    }

    private void LoadInitialIntoBuffer()
    {
        var recent = ReadEntriesCore(_capacity, out var totalLines);
        _lineCount = totalLines;

        foreach (var item in recent)
        {
            // Preserve the original time; re-adding through Add would rewrite
            // every old action as if it happened at this launch.
            _buffer.AddExisting(item);
        }
    }

    private List<CrashBreadcrumb> ReadEntriesCore(int max, out int totalLines)
    {
        totalLines = 0;
        var queue = new Queue<CrashBreadcrumb>(Math.Min(max, 512));
        try
        {
            if (string.IsNullOrEmpty(_path) || !File.Exists(_path))
                return new List<CrashBreadcrumb>();

            foreach (var line in File.ReadLines(_path, Utf8NoBom))
            {
                if (string.IsNullOrWhiteSpace(line)) continue;
                totalLines++;

                try
                {
                    var item = JsonSerializer.Deserialize<CrashBreadcrumb>(line, LineJsonOptions);
                    if (item is null || string.IsNullOrWhiteSpace(item.Message)) continue;
                    queue.Enqueue(item);
                    while (queue.Count > max) queue.Dequeue();
                }
                catch
                {
                    // Skip corrupt lines without losing the rest of the journal.
                }
            }
        }
        catch
        {
        }

        return queue.ToList();
    }

    private void AppendEntryCore(CrashBreadcrumb entry)
    {
        if (string.IsNullOrEmpty(_path)) return;

        try
        {
            if (!string.IsNullOrEmpty(_directory))
                Directory.CreateDirectory(_directory);

            var line = JsonSerializer.Serialize(entry, LineJsonOptions);
            File.AppendAllText(_path, line + Environment.NewLine, Utf8NoBom);
            _lineCount++;

            if (_lineCount > _maxLines)
                TrimFileCore();
        }
        catch
        {
        }
    }

    private void TrimFileCore()
    {
        if (string.IsNullOrEmpty(_path) || string.IsNullOrEmpty(_directory)) return;

        string? tempPath = null;
        try
        {
            if (!File.Exists(_path))
            {
                _lineCount = 0;
                return;
            }

            var lines = File.ReadLines(_path, Utf8NoBom)
                .Where(l => !string.IsNullOrWhiteSpace(l))
                .TakeLast(_maxLines)
                .ToArray();

            tempPath = Path.Combine(_directory, $"{Path.GetFileName(_path)}.{Guid.NewGuid():N}.tmp");
            File.WriteAllLines(tempPath, lines, Utf8NoBom);
            File.Move(tempPath, _path, overwrite: true);
            tempPath = null;
            _lineCount = lines.Length;
        }
        catch
        {
        }
        finally
        {
            if (tempPath is not null)
            {
                try { File.Delete(tempPath); }
                catch { }
            }
        }
    }
}
