using System.Globalization;
using System.Net;
using System.Net.Http.Headers;
using Gannet.Core.Journal;
using Gannet.Core.Models;
using Gannet.Core.Networking;

namespace Gannet.Core.Engine;

public sealed class SegmentedDownloaderOptions
{
    public int ConnectionCount { get; init; } = 8;
    public long MinSlice { get; init; } = 1 << 20;
    // Shared aggregate speed cap; null = unlimited.
    public RateLimiter? RateLimiter { get; init; }
    // Additional per-download caps; every entry applies to every chunk this
    // worker writes. null/empty = none.
    public IReadOnlyList<RateLimiter>? RateLimiters { get; init; }
    public bool DisableReadInactivityTimeout { get; init; }
    // Per-download inactivity budget override (headers + body reads). Null = the downloader-wide SegmentReadInactivityTimeout.
    public TimeSpan? ReadInactivityTimeoutOverride { get; init; }
}

public sealed class DownloadProgress
{
    public required long DownloadedBytes { get; init; }
    public required long TotalBytes { get; init; }
    public double Ratio => TotalBytes <= 0 ? 0 : (double)DownloadedBytes / TotalBytes;
}

public sealed class SegmentedResult
{
    public bool Completed { get; init; }
    public bool Cancelled { get; init; }
    public string? Error { get; init; }
}

// One live segment as seen by the Connections dialog: the worker that owns it,
// its byte range and how much of that range is on disk right now.
public sealed class ConnectionSnapshot
{
    public int Connection { get; init; }
    public int Segment { get; init; }
    public long Start { get; init; }
    public long End { get; init; }
    public long Downloaded { get; init; }
    public SegmentStatus Status { get; init; }
    public long Remaining => Math.Max(End - Start + 1 - Downloaded, 0);
}

public sealed class SegmentedDownloader
{
    internal static TimeSpan SegmentReadInactivityTimeout { get; set; } = TimeSpan.FromSeconds(30);

    internal static TimeSpan? EffectiveReadInactivityTimeout(SegmentedDownloaderOptions options)
        => options.DisableReadInactivityTimeout ? null : (options.ReadInactivityTimeoutOverride ?? SegmentReadInactivityTimeout);

    private readonly IFileRangeSource _source;
    private readonly SegmentedDownloaderOptions _options;
    private readonly DownloadJournal _journal;
    private readonly List<SegmentState> _segments = [];
    private readonly object _gate = new();
    private long _totalDownloaded;
    private DownloadJournalData _data;
    private Timer? _flushTimer;
    private string _filePath = string.Empty;

    public event Action<DownloadProgress>? Progress;
    public event Action<SegmentState>? SegmentCompleted;

    // Point-in-time view for the Connections dialog: one row per segment, the
    // worker label from SegmentState.Owner (0-based -> Conn 1..N). Running rows
    // first, then pending, then completed; no mutation of the engine state.
    public IReadOnlyList<ConnectionSnapshot> SnapshotConnections()
    {
        lock (_gate)
        {
            return _segments
                .Select(s => new ConnectionSnapshot
                {
                    Connection = s.Owner + 1,
                    Segment = s.Index + 1,
                    Start = s.Start,
                    End = s.End,
                    Downloaded = s.Downloaded,
                    Status = s.Status
                })
                .OrderBy(c => c.Status switch
                {
                    SegmentStatus.Running => 0,
                    SegmentStatus.Pending => 1,
                    _ => 2
                })
                .ThenBy(c => c.Connection)
                .ThenBy(c => c.Segment)
                .ToList();
        }
    }

    public SegmentedDownloader(HttpClient http, DownloadJournalData data, string journalPath, SegmentedDownloaderOptions? options = null)
        : this(new HttpFileRangeSource(http, data.Url, data.TotalSize), data, journalPath, options)
    {
    }

    public SegmentedDownloader(IFileRangeSource source, DownloadJournalData data, string journalPath, SegmentedDownloaderOptions? options = null)
    {
        _source = source;
        _data = data;
        _options = options ?? new SegmentedDownloaderOptions();
        _journal = new DownloadJournal(journalPath);
        _segments.AddRange(data.Segments);
        foreach (var segment in _segments)
        {
            if (segment.Status != SegmentStatus.Completed)
            {
                segment.Status = SegmentStatus.Pending;
                segment.Owner = 0;
            }
        }
        if (data.AcceptRanges == false && data.Segments.Count != 1)
        {
            var only = _segments[0];
            only.Start = 0;
            only.End = data.TotalSize - 1;
            only.Downloaded = 0;
            _segments.Clear();
            _segments.Add(only);
        }
        // Seed cumulative progress from every segment (including partial in-progress
        // ranges resumed at Start + Downloaded), not only completed segments.
        _totalDownloaded = _segments.Sum(s =>
        {
            var length = Math.Max(s.End - s.Start + 1, 0);
            return Math.Clamp(s.Downloaded, 0, length);
        });
    }

    public static Task<DownloadJournalData> ProbeAsync(HttpClient http, Uri url, CancellationToken ct = default) =>
        ProbeAsync(http, url, null, ct);

    public static async Task<DownloadJournalData> ProbeAsync(HttpClient http, Uri url,
        FtpCredentials? ftpCredentials, CancellationToken ct = default,
        FtpProxySettings? ftpProxy = null)
    {
        if (FtpProtocol.IsFtp(url))
            return await FtpProtocol.ProbeAsync(url, ftpCredentials, ftpProxy, ct);

        long? urlClen = null;
        var urlStr = url.ToString();
        var clenMatch = System.Text.RegularExpressions.Regex.Match(urlStr, @"[?&/]clen[=/](\d+)");
        if (clenMatch.Success && long.TryParse(clenMatch.Groups[1].Value, out var parsedClen) && parsedClen > 0)
        {
            urlClen = parsedClen;
        }

        try
        {
            using var head = new HttpRequestMessage(HttpMethod.Head, url);
            using var headResponse = await http.SendAsync(head, HttpCompletionOption.ResponseHeadersRead, ct);
            if (headResponse.IsSuccessStatusCode && headResponse.Content.Headers.ContentLength is long length && length > 1)
            {
                var accept = headResponse.Headers.AcceptRanges.Contains("bytes");
                return BuildPlan(url, length, accept, headResponse.Headers.ETag?.ToString(),
                    headResponse.Content.Headers.LastModified?.ToString("R"), DispositionFileName(headResponse));
            }
        }
        catch (Exception) { /* Some media CDNs reject HEAD; fall back to Range GET */ }

        HttpResponseMessage? rangeResponse = null;
        try
        {
            using var range = new HttpRequestMessage(HttpMethod.Get, url);
            range.Headers.Range = new RangeHeaderValue(0, 0);
            rangeResponse = await http.SendAsync(range, HttpCompletionOption.ResponseHeadersRead, ct);
        }
        catch (Exception) when (urlClen is not null)
        {
            return BuildPlan(url, urlClen.Value, true, null, null);
        }

        using (rangeResponse)
        {
            if (rangeResponse is null || !rangeResponse.IsSuccessStatusCode)
            {
                if (urlClen is not null)
                {
                    return BuildPlan(url, urlClen.Value, true, null, null);
                }
                var code = rangeResponse is not null ? (int)rangeResponse.StatusCode : 0;
                throw new HttpRequestException($"Probe failed: HTTP {code}");
            }

            if (!DownloadResponseValidator.ValidateHttpResponse(rangeResponse, url.ToString(), out var probeError))
            {
                throw new HttpRequestException(probeError ?? "Probe returned invalid response headers.");
            }

            var total = rangeResponse.Content.Headers.ContentRange is { HasLength: true, Length: long crTotal } && crTotal > 1 ? (long?)crTotal : null;
            if (total is null && urlClen is not null) total = urlClen;
            if (total is null && rangeResponse.Content.Headers.ContentLength is long cl && cl > 1) total = cl;
            if (total is null || total <= 0)
            {
                if (urlClen is not null) total = urlClen;
                else return BuildPlan(url, 0, false, rangeResponse.Headers.ETag?.ToString(),
                    rangeResponse.Content.Headers.LastModified?.ToString("R"), DispositionFileName(rangeResponse));
            }
            var acceptRanges = (int)rangeResponse.StatusCode == 206 || (urlClen is not null);
            return BuildPlan(url, total.Value, acceptRanges, rangeResponse.Headers.ETag?.ToString(),
                rangeResponse.Content.Headers.LastModified?.ToString("R"), DispositionFileName(rangeResponse));
        }
    }

    internal static DownloadJournalData BuildPlan(Uri url, long length, bool acceptRanges, string? etag,
        string? lastModified, string? fileName = null)
    {
        var data = new DownloadJournalData
        {
            Url = url.ToString(),
            TotalSize = length,
            AcceptRanges = acceptRanges,
            FileName = fileName,
            ETag = etag,
            LastModified = lastModified,
            StartedAt = DateTime.UtcNow,
            Segments = acceptRanges ? Segmentation.PlanSegments(length, 8) : Segmentation.PlanSegments(length, 1)
        };
        return data;
    }

    private static string? DispositionFileName(HttpResponseMessage response)
    {
        var disposition = response.Content.Headers.ContentDisposition;
        if (disposition is null) return null;
        var name = disposition.FileNameStar ?? disposition.FileName;
        if (string.IsNullOrWhiteSpace(name)) return null;
        name = name.Trim().Trim('"');
        if (name.Length == 0) return null;
        // Never let a server name escape the save directory or carry invalid
        // Windows path characters into the target path.
        var baseName = Path.GetFileName(name.Replace('\\', '/'));
        if (string.IsNullOrWhiteSpace(baseName) || baseName == "." || baseName == "..") return null;
        return baseName.IndexOfAny(Path.GetInvalidFileNameChars()) >= 0 ? null : baseName;
    }

    public async Task<SegmentedResult> RunAsync(string filePath, CancellationToken ct = default)
    {
        _filePath = filePath;
        PrepareFile(filePath, ct);

        _flushTimer = new Timer(_ => Flush(), null, TimeSpan.FromSeconds(15), TimeSpan.FromSeconds(15));
        try
        {
            var workers = Enumerable.Range(0, _options.ConnectionCount).Select(i => WorkerLoopAsync(i, ct)).ToArray();
            try
            {
                await Task.WhenAll(workers);
            }
            catch when (ct.IsCancellationRequested)
            {
            }
        }
        finally
        {
            _flushTimer.Dispose();
        }
        Flush();

        lock (_gate)
        {
            var allDone = _segments.All(s => s.Status == SegmentStatus.Completed || s.IsComplete);
            return new SegmentedResult { Completed = allDone, Cancelled = ct.IsCancellationRequested };
        }
    }

    private void PrepareFile(string filePath, CancellationToken ct)
    {
        var dir = Path.GetDirectoryName(filePath);
        if (!string.IsNullOrEmpty(dir)) Directory.CreateDirectory(dir);
        // A scanner, indexer or VM player may be holding the target when the run
        // starts (or resumes); wait for it to let go instead of failing the row.
        using var fs = FileAccessRetry.Open(filePath, FileMode.OpenOrCreate, FileAccess.Write,
            FileShare.ReadWrite, 0, FileOptions.None, ct);
        if (_data.TotalSize > 0 && fs.Length != _data.TotalSize) fs.SetLength(_data.TotalSize);
    }

    private async Task WorkerLoopAsync(int workerId, CancellationToken ct)
    {
        var buffer = new byte[64 << 10].AsMemory();
        while (true)
        {
            var segment = Claim(workerId);
            if (segment is null) return;
            try
            {
                await DownloadSegmentAsync(segment, buffer, ct);
                segment.Status = SegmentStatus.Completed;
                OnSegmentCompleted(segment);
            }
            catch (OperationCanceledException)
            {
                return;
            }
            catch (Exception) when (ct.IsCancellationRequested)
            {
                return;
            }
            catch (Exception ex) when (ex is not OperationCanceledException)
            {
                ReleaseSegment(segment);
                Flush();
                throw;
            }
        }
    }

    private SegmentState? Claim(int workerId)
    {
        lock (_gate)
        {
            var pending = _segments.FirstOrDefault(s => s.Status == SegmentStatus.Pending && !s.IsComplete);
            if (pending is not null)
            {
                pending.Status = SegmentStatus.Running;
                pending.Owner = workerId;
                return pending;
            }
            var candidate = _segments
                .Where(s => s.Status == SegmentStatus.Running && s.Owner != workerId && s.Remaining >= 2 * _options.MinSlice)
                .OrderByDescending(s => s.Remaining)
                .FirstOrDefault();
            if (candidate is null) return null;
            if (Segmentation.TrySplit(candidate, _segments.Count, _options.MinSlice, workerId, out var extra))
            {
                var child = extra!;
                child.Status = SegmentStatus.Running;
                _segments.Add(child);
                _data.Segments.Add(child);
                return child;
            }
            return null;
        }
    }

    private void ReleaseSegment(SegmentState segment)
    {
        lock (_gate)
        {
            segment.Status = SegmentStatus.Pending;
            segment.Owner = 0;
        }
    }

    private async Task DownloadSegmentAsync(SegmentState segment, Memory<byte> buffer, CancellationToken ct)
    {
        var effectiveTimeout = EffectiveReadInactivityTimeout(_options);
        var position = segment.Start + segment.Downloaded;
        FileStream? fs = null;
        try
        {
            while (position <= segment.End)
            {
                ct.ThrowIfCancellationRequested();

                if (fs is null)
                {
                    // bufferSize 0: every WriteAsync reaches the OS immediately, so the journal's
                    // 'written' count can never exceed what an abrupt process-kill leaves on disk.
                    fs = FileAccessRetry.Open(_filePath, FileMode.Open, FileAccess.Write,
                        FileShare.ReadWrite, 0, FileOptions.Asynchronous, ct);
                    fs.Position = position;
                }

                await using var stream = await OpenWithTimeoutAsync(position, segment.End, ct, effectiveTimeout);
                while (true)
                {
                    int read;
                    if (effectiveTimeout is null)
                    {
                        read = await stream.ReadAsync(buffer, ct);
                    }
                    else
                    {
                        using var readTimeoutCts = CancellationTokenSource.CreateLinkedTokenSource(ct);
                        readTimeoutCts.CancelAfter(effectiveTimeout.Value);
                        try
                        {
                            read = await stream.ReadAsync(buffer, readTimeoutCts.Token);
                        }
                        catch (OperationCanceledException) when (!ct.IsCancellationRequested && readTimeoutCts.IsCancellationRequested)
                        {
                            throw new DownloadStallTimeoutException(
                                $"Download stalled: no data received for {FormatTimeoutSeconds(effectiveTimeout.Value)}s");
                        }
                    }
                    if (read <= 0) break;

                    ct.ThrowIfCancellationRequested();
                    if (position + read > segment.End + 1)
                    {
                        read = (int)(segment.End + 1 - position);
                    }
                    var limiter = _options.RateLimiter;
                    if (limiter is not null) await limiter.AcquireAsync(read, ct);
                    if (_options.RateLimiters is { Count: > 0 } extra)
                    {
                        foreach (var chained in extra)
                        {
                            await chained.AcquireAsync(read, ct);
                        }
                    }
                    await fs.WriteAsync(buffer[..read], ct);
                    position += read;
                    segment.Downloaded += read;
                    var totalNow = Interlocked.Add(ref _totalDownloaded, read);
                    Progress?.Invoke(new DownloadProgress { DownloadedBytes = totalNow, TotalBytes = _data.TotalSize });
                }

                if (position > segment.End) break;
            }
        }
        finally
        {
            fs?.Dispose();
        }
    }

    private async Task<Stream> OpenWithTimeoutAsync(long from, long to, CancellationToken ct, TimeSpan? timeout)
    {
        if (timeout is not { } limit) return await _source.OpenAsync(from, to, ct);
        using var openTimeoutCts = CancellationTokenSource.CreateLinkedTokenSource(ct);
        openTimeoutCts.CancelAfter(limit);
        try
        {
            return await _source.OpenAsync(from, to, openTimeoutCts.Token);
        }
        catch (OperationCanceledException) when (!ct.IsCancellationRequested && openTimeoutCts.IsCancellationRequested)
        {
            throw new DownloadStallTimeoutException($"Download stalled: no data received for {FormatTimeoutSeconds(limit)}s");
        }
    }

    private static string FormatTimeoutSeconds(TimeSpan timeout)
    {
        var seconds = timeout.TotalSeconds;
        if (Math.Abs(seconds - Math.Round(seconds)) < 0.001)
        {
            return ((int)Math.Round(seconds)).ToString(CultureInfo.InvariantCulture);
        }
        return seconds.ToString("0.##", CultureInfo.InvariantCulture);
    }

    private void OnSegmentCompleted(SegmentState segment)
    {
        Flush();
        SegmentCompleted?.Invoke(segment);
    }

    public void Flush()
    {
        DownloadJournalData snapshot;
        lock (_gate)
        {
            snapshot = new DownloadJournalData
            {
                Url = _data.Url,
                TotalSize = _data.TotalSize,
                AcceptRanges = _data.AcceptRanges,
                ETag = _data.ETag,
                LastModified = _data.LastModified,
                StartedAt = _data.StartedAt,
                SavedAt = _data.SavedAt,
                Segments = _segments.Select(s => new SegmentState
                {
                    Index = s.Index,
                    Start = s.Start,
                    End = s.End,
                    Downloaded = s.Downloaded,
                    Status = s.Status
                }).ToList()
            };
        }
        try
        {
            _journal.Save(snapshot);
        }
        catch (IOException)
        {
            // A checkpoint is advisory: an external holder on the journal must
            // not abort a transfer that is otherwise writing fine. The next
            // flush republishes the same snapshot.
        }
    }

    public long TotalDownloaded => Interlocked.Read(ref _totalDownloaded);
}
