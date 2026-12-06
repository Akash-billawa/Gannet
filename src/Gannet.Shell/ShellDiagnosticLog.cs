using System.IO;
using System.Text;
using Gannet.Core.Models;
using Gannet.Core.Security;

namespace Gannet.Shell;

internal sealed class ShellDiagnosticLog
{
    internal static ShellDiagnosticLog Default { get; } = new();

    private readonly ILogRedactor _redactor;
    private readonly long _maxTotalBytes;
    private readonly object _gate = new();
    private readonly Dictionary<string, long> _sizes = new(StringComparer.OrdinalIgnoreCase);
    private readonly HashSet<string> _disabledPaths = new(StringComparer.OrdinalIgnoreCase);
    private long _totalBytes;

    internal ShellDiagnosticLog(ILogRedactor? redactor = null, ResourceLimitsPolicy? limits = null)
    {
        _redactor = redactor ?? new LogRedactor();
        _maxTotalBytes = ResourceLimitsPolicy.Clamp(limits).MaxLogTotalBytes;
    }

    internal void Append(string path, string? message)
    {
        if (string.IsNullOrEmpty(message)) return;
        string redacted;
        try
        {
            redacted = _redactor.Redact(TrackerSecret.RedactUrl(message)) ?? "";
        }
        catch
        {
            return;
        }
        if (redacted.Length == 0) return;

        byte[] bytes;
        try { bytes = Encoding.UTF8.GetBytes(redacted); }
        catch { return; }
        if (bytes.Length > _maxTotalBytes) return;

        string fullPath;
        try { fullPath = Path.GetFullPath(path); }
        catch { return; }

        lock (_gate)
        {
            if (_disabledPaths.Contains(fullPath)) return;
            var known = _sizes.TryGetValue(fullPath, out var tracked) ? tracked : 0;
            if (!TryGetLength(fullPath, out var current))
            {
                _disabledPaths.Add(fullPath);
                return;
            }
            _totalBytes += current - known;
            _sizes[fullPath] = current;

            if (_totalBytes + bytes.Length > _maxTotalBytes)
            {
                if (current == 0) return;
                try { File.Delete(fullPath); }
                catch
                {
                    _disabledPaths.Add(fullPath);
                    return;
                }
                _totalBytes -= current;
                _sizes[fullPath] = 0;
                current = 0;
            }
            if (_totalBytes + bytes.Length > _maxTotalBytes) return;

            try
            {
                Directory.CreateDirectory(Path.GetDirectoryName(fullPath)!);
                using var stream = new FileStream(fullPath, FileMode.Append, FileAccess.Write, FileShare.ReadWrite,
                    4096, FileOptions.WriteThrough);
                stream.Write(bytes);
                stream.Flush(flushToDisk: true);
                _totalBytes += bytes.Length;
                _sizes[fullPath] = current + bytes.Length;
            }
            catch
            {
                if (TryGetLength(fullPath, out var after))
                {
                    _totalBytes += after - _sizes[fullPath];
                    _sizes[fullPath] = after;
                }
                else
                {
                    _disabledPaths.Add(fullPath);
                }
            }
        }
    }

    private static bool TryGetLength(string path, out long length)
    {
        try
        {
            length = File.Exists(path) ? new FileInfo(path).Length : 0;
            return true;
        }
        catch
        {
            length = 0;
            return false;
        }
    }
}
