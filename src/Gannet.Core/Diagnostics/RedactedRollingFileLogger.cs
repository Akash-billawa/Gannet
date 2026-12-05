using System.Text;
using System.Text.Json;
using Gannet.Core.Security;

namespace Gannet.Core.Diagnostics;

public sealed class RedactedRollingFileLogger : IRedactedLogWriter
{
    private readonly string _directory;
    private readonly long _maxTotalBytes;
    private readonly long _segmentBytes;
    private readonly ILogRedactor _redactor;
    private readonly ISafeFileGuard _guard;
    private readonly SemaphoreSlim _gate = new(1, 1);
    private readonly string _currentPath;
    private readonly string _rootForGuard;

    public RedactedRollingFileLogger(string directory, long? maxTotalBytes = null, long? segmentBytes = null,
        ILogRedactor? redactor = null, ISafeFileGuard? guard = null)
    {
        _directory = Path.GetFullPath(directory);
        Directory.CreateDirectory(_directory);
        _maxTotalBytes = maxTotalBytes ?? ResourceLimitsPolicy.Default.MaxLogTotalBytes;
        _segmentBytes = segmentBytes ?? Math.Min(2 * 1024 * 1024, Math.Max(1024, _maxTotalBytes / 8));
        _redactor = redactor ?? new LogRedactor();
        _guard = guard ?? new SafeFileGuard();
        _rootForGuard = Directory.GetParent(_directory)?.FullName ?? _directory;
        _currentPath = Path.Combine(_directory, "gannet.log");
        _guard.AssertNoReparsePointsInPath(_rootForGuard, _directory);
        _guard.AssertNoReparsePointsInPath(_rootForGuard, _currentPath);
    }

    public async Task WriteAsync(DiagnosticLogLevel level, string message, string? source = null,
        CancellationToken ct = default)
    {
        var entry = new DiagnosticLogEntry(DateTimeOffset.UtcNow, level,
            _redactor.Redact(message), source is null ? null : _redactor.Redact(source));
        var line = JsonSerializer.Serialize(entry) + Environment.NewLine;
        await _gate.WaitAsync(ct).ConfigureAwait(false);
        try
        {
            _guard.AssertNoReparsePointsInPath(_rootForGuard, _currentPath);
            await using (var stream = new FileStream(_currentPath, FileMode.Append, FileAccess.Write,
                             FileShare.Read, 4096, FileOptions.Asynchronous))
            {
                var bytes = Encoding.UTF8.GetBytes(line);
                await stream.WriteAsync(bytes, ct).ConfigureAwait(false);
                await stream.FlushAsync(ct).ConfigureAwait(false);
            }
            await EnforceCapAsync(ct).ConfigureAwait(false);
        }
        finally { _gate.Release(); }
    }

    public async Task<IReadOnlyList<DiagnosticLogEntry>> ReadRecentEntriesAsync(int maxLines = 200,
        CancellationToken ct = default)
    {
        await _gate.WaitAsync(ct).ConfigureAwait(false);
        try
        {
            var entries = new List<DiagnosticLogEntry>();
            foreach (var path in OrderedLogFiles())
            {
                if (!File.Exists(path)) continue;
                var lines = await File.ReadAllLinesAsync(path, ct).ConfigureAwait(false);
                foreach (var line in lines.Reverse())
                {
                    try
                    {
                        var entry = JsonSerializer.Deserialize<DiagnosticLogEntry>(line);
                        if (entry is not null) entries.Add(entry);
                    }
                    catch (JsonException) { }
                    if (entries.Count >= maxLines) return entries.ToArray();
                }
            }
            return entries.ToArray();
        }
        finally { _gate.Release(); }
    }

    private IEnumerable<string> OrderedLogFiles()
    {
        yield return _currentPath;
        for (var i = 1; i < 64; i++) yield return Path.Combine(_directory, $"gannet.log.{i}");
    }

    private async Task EnforceCapAsync(CancellationToken ct)
    {
        var files = OrderedLogFiles().Where(File.Exists).ToArray();
        var current = new FileInfo(_currentPath);
        if (current.Exists && current.Length > _segmentBytes) Rotate();

        files = OrderedLogFiles().Where(File.Exists).ToArray();
        var total = files.Sum(p => new FileInfo(p).Length);
        while (total > _maxTotalBytes && files.Length > 1)
        {
            File.Delete(files[^1]); // oldest rotated file
            files = files[..^1];
            total = files.Sum(p => new FileInfo(p).Length);
        }
        if (total > _maxTotalBytes && files.Length == 1)
        {
            var keep = Encoding.UTF8.GetBytes(_redactor.Redact("Log truncated to enforce size cap.") + Environment.NewLine);
            await File.WriteAllBytesAsync(files[0], keep, ct).ConfigureAwait(false);
        }
    }

    private void Rotate()
    {
        for (var i = 62; i >= 1; i--)
        {
            var source = Path.Combine(_directory, i == 1 ? "gannet.log.1" : $"gannet.log.{i}");
            var target = Path.Combine(_directory, $"gannet.log.{i + 1}");
            if (!File.Exists(source)) continue;
            if (File.Exists(target)) File.Delete(target);
            File.Move(source, target);
        }
        File.Move(_currentPath, Path.Combine(_directory, "gannet.log.1"));
    }

    public ValueTask DisposeAsync()
    {
        _gate.Dispose();
        return ValueTask.CompletedTask;
    }
}
