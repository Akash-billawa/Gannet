using System;
using System.Collections.Generic;
using System.Text.RegularExpressions;
using Gannet.Core.Journal;

namespace Gannet.Core.Observer;

// TASK 0.72 (Phase C): tail the engine log, parse error/tracker/abort lines,
// redact to scheme://host:port only, and rate-limit. Debug escalation for 60 s
// is a caller-injected action; this type records the decision.
public sealed class TorrentLogTap
{
    private static readonly Regex TrackerLine = new(@"(https?|udp)://[^\s]+", RegexOptions.Compiled | RegexOptions.IgnoreCase);
    private static readonly Regex ErrorCode = new(@"errorCode\s*=\s*(\d+)", RegexOptions.Compiled | RegexOptions.IgnoreCase);
    private static readonly string[] Interesting =
    {
        "Exception:", "errorCode=", "download aborted", "Failed to "
    };

    private readonly Dictionary<string, int> _perTorrentThisSecond = new(StringComparer.Ordinal);
    private int _totalThisSecond;
    private DateTime _second = DateTime.UtcNow;

    public bool IsInteresting(string line) => Array.Exists(Interesting, k => line.Contains(k, StringComparison.OrdinalIgnoreCase));

    public int? ParseErrorCode(string line)
    {
        var m = ErrorCode.Match(line);
        return m.Success && int.TryParse(m.Groups[1].Value, out var c) ? c : null;
    }

    // Emits only scheme://host:port for any URL in the line; drops path/query/
    // fragment and never emits an IP. Returns null for benign lines.
    public string? RedactLine(string? line)
    {
        if (string.IsNullOrWhiteSpace(line) || !IsInteresting(line)) return null;
        var hosts = new List<string>();
        foreach (Match m in TrackerLine.Matches(line))
        {
            var u = m.Value;
            var schemeEnd = u.IndexOf("://", StringComparison.Ordinal);
            if (schemeEnd < 0) continue;
            var rest = u.Substring(schemeEnd + 3);
            var slash = rest.IndexOfAny(new[] { '/', '?', '#' });
            var hostPort = slash < 0 ? rest : rest.Substring(0, slash);
            hosts.Add(u.Substring(0, schemeEnd + 3) + hostPort);
        }
        var code = ParseErrorCode(line);
        var detail = hosts.Count > 0 ? string.Join(" ", hosts) : "no-url";
        return JournalRedactor.Redact($"log.tap code={code?.ToString() ?? "n/a"} target={detail}");
    }

    public bool Allow(string reaadmId)
    {
        var now = DateTime.UtcNow;
        if ((now - _second).TotalSeconds >= 1)
        {
            _second = now;
            _perTorrentThisSecond.Clear();
            _totalThisSecond = 0;
        }
        var per = _perTorrentThisSecond.TryGetValue(reaadmId, out var p) ? p : 0;
        if (per >= 5 || _totalThisSecond >= 20) return false;
        _perTorrentThisSecond[reaadmId] = per + 1;
        _totalThisSecond++;
        return true;
    }
}
