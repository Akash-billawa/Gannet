using System.Net;
using System.Net.Http.Headers;

namespace ReaDM.Core.Engine;

public sealed record DashPlan(
    Uri ManifestUri,
    DashRepresentation Video,
    DashRepresentation? Audio,
    long TotalBytes,
    string Quality,
    TimeSpan Duration);

public sealed class DashDownloader
{
    private readonly HttpClient _http;
    private readonly int _connections;
    private readonly RateLimiter? _limiter;

    public DashDownloader(HttpClient http, int connections = 8, RateLimiter? limiter = null)
    {
        _http = http;
        _connections = Math.Clamp(connections, 1, 16);
        _limiter = limiter;
    }

    public static string ContainerExtension => ".mp4";

    public static async Task<DashPlan> PrepareAsync(HttpClient http, Uri manifestUri,
        string? videoId = null, string? audioId = null, CancellationToken ct = default)
    {
        if (manifestUri.Scheme is not ("http" or "https"))
        {
            throw new InvalidOperationException("DASH URL must be http(s)");
        }
        var text = await FetchTextAsync(http, manifestUri, ct);
        var manifest = DashManifestParser.Parse(text, manifestUri);
        var video = SelectVideo(manifest, videoId);
        var audio = SelectAudio(manifest, audioId);
        EnsureMp4(video);
        if (audio is not null) EnsureMp4(audio);
        var total = await ProbeAsync(http, video, manifest.Duration, ct);
        if (audio is not null)
        {
            total += await ProbeAsync(http, audio, manifest.Duration, ct);
        }
        return new DashPlan(manifestUri, video, audio, total, video.Quality, manifest.Duration);
    }

    public async Task<long> RunAsync(DashPlan plan, string targetPath, Action<long, long>? progress,
        CancellationToken ct = default)
    {
        var directory = Path.GetDirectoryName(targetPath);
        if (!string.IsNullOrEmpty(directory)) Directory.CreateDirectory(directory);
        var work = Path.Combine(Path.GetTempPath(), "readm-dash-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(work);
        var tempTarget = Path.Combine(work, "output.mp4");
        long downloaded = 0;
        var reportGate = 0L;
        var total = plan.TotalBytes;

        void AddBytes(long bytes) => Interlocked.Add(ref downloaded, bytes);
        void Report()
        {
            if (progress is null) return;
            var now = Environment.TickCount64;
            var previous = Interlocked.Read(ref reportGate);
            if (now - previous < 100) return;
            Interlocked.Exchange(ref reportGate, now);
            var current = Interlocked.Read(ref downloaded);
            var effectiveTotal = total > 0 ? Math.Max(total, current) : current;
            progress(current, effectiveTotal);
        }

        try
        {
            var videoPath = Path.Combine(work, "video.mp4");
            var audioPath = plan.Audio is null ? null : Path.Combine(work, "audio.m4a");
            using var gate = new SemaphoreSlim(_connections);
            var tasks = new List<Task>();
            var videoParts = AddTrackTasks(plan.Video, videoPath, "v", gate, tasks, AddBytes, Report, ct);
            var audioParts = plan.Audio is null || audioPath is null
                ? null
                : AddTrackTasks(plan.Audio, audioPath, "a", gate, tasks, AddBytes, Report, ct);
            await Task.WhenAll(tasks);
            ct.ThrowIfCancellationRequested();
            Concatenate(videoPath, videoParts, ct);
            if (audioPath is not null && audioParts is not null)
            {
                Concatenate(audioPath, audioParts, ct);
            }
            await Task.Run(() => DashMuxer.Mux(videoPath, audioPath, tempTarget), ct);
            var written = new FileInfo(tempTarget).Length;
            File.Move(tempTarget, targetPath, overwrite: true);
            progress?.Invoke(written, written);
            return written;
        }
        catch
        {
            try
            {
                File.Delete(tempTarget);
            }
            catch
            {
            }
            throw;
        }
        finally
        {
            try
            {
                Directory.Delete(work, recursive: true);
            }
            catch
            {
            }
        }
    }

    private List<string> AddTrackTasks(DashRepresentation track, string targetPath, string prefix,
        SemaphoreSlim gate, List<Task> tasks, Action<long> add, Action report, CancellationToken ct)
    {
        var work = Path.GetDirectoryName(targetPath) ?? ".";
        var partDirectory = Path.Combine(work, prefix + "-parts");
        Directory.CreateDirectory(partDirectory);
        var parts = new List<string>();
        if (track.InitializationUri is not null)
        {
            var initPath = Path.Combine(partDirectory, "000000.init");
            parts.Add(initPath);
            tasks.Add(Task.Run(async () =>
            {
                await gate.WaitAsync(ct);
                try
                {
                    await DownloadPartWithRetryAsync(track.InitializationUri, null, null, initPath, add, report, ct);
                }
                finally
                {
                    gate.Release();
                }
            }, ct));
        }
        for (var i = 0; i < track.Segments.Count; i++)
        {
            var index = i;
            var segment = track.Segments[index];
            var partPath = Path.Combine(partDirectory, $"{index + 1:D6}.seg");
            parts.Add(partPath);
            tasks.Add(Task.Run(async () =>
            {
                await gate.WaitAsync(ct);
                try
                {
                    await DownloadPartWithRetryAsync(segment.Uri, segment.RangeStart, segment.RangeLength, partPath,
                        add, report, ct);
                }
                finally
                {
                    gate.Release();
                }
            }, ct));
        }
        return parts;
    }

    private async Task DownloadPartWithRetryAsync(Uri uri, long? rangeStart, long? rangeLength,
        string path, Action<long> add, Action report, CancellationToken ct)
    {
        Exception? last = null;
        for (var attempt = 0; attempt < 3; attempt++)
        {
            ct.ThrowIfCancellationRequested();
            try
            {
                await DownloadPartAsync(uri, rangeStart, rangeLength, path, add, report, ct);
                return;
            }
            catch (OperationCanceledException)
            {
                throw;
            }
            catch (DashDrmException)
            {
                throw;
            }
            catch (Exception ex)
            {
                last = ex;
                try
                {
                    File.Delete(path);
                }
                catch
                {
                }
                await Task.Delay(250 * (attempt + 1), ct);
            }
        }
        throw last ?? new IOException("DASH segment download failed");
    }

    private async Task DownloadPartAsync(Uri uri, long? rangeStart, long? rangeLength,
        string path, Action<long> add, Action report, CancellationToken ct)
    {
        using var response = await SendAsync(uri, rangeStart, rangeLength, ct);
        if (!response.IsSuccessStatusCode)
        {
            throw new HttpRequestException(
                $"DASH request failed with {(int)response.StatusCode} for {uri.GetLeftPart(UriPartial.Path)}");
        }
        await using var source = await response.Content.ReadAsStreamAsync(ct);
        await using var output = new FileStream(path, FileMode.Create, FileAccess.Write, FileShare.None);
        var chunk = new byte[81920];
        while (true)
        {
            var read = await source.ReadAsync(chunk, ct);
            if (read <= 0) break;
            add(read);
            report();
            await output.WriteAsync(chunk.AsMemory(0, read), ct);
        }
    }

    private async Task<HttpResponseMessage> SendAsync(Uri uri, long? rangeStart, long? rangeLength,
        CancellationToken ct)
    {
        using var request = new HttpRequestMessage(HttpMethod.Get, uri);
        if (rangeStart is { } start && rangeLength is { } length && length > 0)
        {
            request.Headers.Range = new RangeHeaderValue(start, start + length - 1);
        }
        var response = await _http.SendAsync(request, HttpCompletionOption.ResponseHeadersRead, ct);
        if (response.StatusCode is HttpStatusCode.RequestTimeout or HttpStatusCode.TooManyRequests
            or HttpStatusCode.InternalServerError or HttpStatusCode.BadGateway
            or HttpStatusCode.ServiceUnavailable or HttpStatusCode.GatewayTimeout)
        {
            response.Dispose();
            throw new HttpRequestException($"DASH request failed with {(int)response.StatusCode}");
        }
        return response;
    }

    private static void Concatenate(string targetPath, IReadOnlyList<string> parts, CancellationToken ct)
    {
        using var output = new FileStream(targetPath, FileMode.Create, FileAccess.Write, FileShare.None);
        foreach (var part in parts)
        {
            ct.ThrowIfCancellationRequested();
            using var input = File.OpenRead(part);
            input.CopyTo(output);
        }
    }

    private static DashRepresentation SelectVideo(DashManifest manifest, string? videoId)
    {
        if (!string.IsNullOrWhiteSpace(videoId))
        {
            var wanted = manifest.Videos.FirstOrDefault(v =>
                string.Equals(v.Id, videoId, StringComparison.Ordinal));
            if (wanted is null)
            {
                throw new InvalidOperationException($"DASH video representation '{videoId}' was not found");
            }
            if (wanted.IsProtected) throw new DashDrmException("DRM-protected DASH video (not supported)");
            return wanted;
        }
        var clear = manifest.Videos.Where(v => !v.IsProtected).ToList();
        if (clear.Count == 0) throw new DashDrmException("DRM-protected DASH video (not supported)");
        return clear.OrderByDescending(v => v.Bandwidth).First();
    }

    private static DashRepresentation? SelectAudio(DashManifest manifest, string? audioId)
    {
        if (!string.IsNullOrWhiteSpace(audioId))
        {
            var wanted = manifest.Audios.FirstOrDefault(a =>
                string.Equals(a.Id, audioId, StringComparison.Ordinal));
            if (wanted is null)
            {
                throw new InvalidOperationException($"DASH audio representation '{audioId}' was not found");
            }
            if (wanted.IsProtected) throw new DashDrmException("DRM-protected DASH audio (not supported)");
            return wanted;
        }
        return manifest.Audios.Where(a => !a.IsProtected)
            .OrderByDescending(a => a.IsMain)
            .ThenByDescending(a => a.Bandwidth)
            .FirstOrDefault();
    }

    private static void EnsureMp4(DashRepresentation track)
    {
        if (track.Segments.Count == 0) throw new InvalidOperationException("DASH representation has no segments");
        if (!track.MimeType.Contains("mp4", StringComparison.OrdinalIgnoreCase)
            && !track.Codecs.Contains("mp4a", StringComparison.OrdinalIgnoreCase)
            && !track.Codecs.Contains("avc", StringComparison.OrdinalIgnoreCase)
            && !track.Codecs.Contains("hvc", StringComparison.OrdinalIgnoreCase)
            && !track.Codecs.Contains("hev", StringComparison.OrdinalIgnoreCase))
        {
            throw new InvalidOperationException("DASH representation is not MP4");
        }
    }

    private static async Task<string> FetchTextAsync(HttpClient http, Uri uri, CancellationToken ct)
    {
        using var response = await http.GetAsync(uri, ct);
        response.EnsureSuccessStatusCode();
        var text = await response.Content.ReadAsStringAsync(ct);
        if (text.Length > 4 * 1024 * 1024) throw new InvalidOperationException("DASH manifest is too large");
        return text;
    }

    private static async Task<long> ProbeAsync(HttpClient http, DashRepresentation track, TimeSpan duration,
        CancellationToken ct)
    {
        long total = 0;
        if (track.InitializationUri is { } init)
        {
            var declared = await ProbeSizeAsync(http, init, null, null, ct);
            if (declared is > 0) total += declared.Value;
        }

        var sample = Math.Min(track.Segments.Count, 8);
        long sampled = 0;
        var sampledCount = 0;
        for (var i = 0; i < sample; i++)
        {
            var segment = track.Segments[i];
            var declared = await ProbeSizeAsync(http, segment.Uri, segment.RangeStart, segment.RangeLength, ct);
            if (declared is not > 0) continue;
            total += declared.Value;
            sampled += declared.Value;
            sampledCount++;
        }
        if (sampledCount > 0 && track.Segments.Count > sample)
        {
            var average = sampled / sampledCount;
            total += average * (track.Segments.Count - sample);
        }
        if (total <= 0 && track.Bandwidth > 0 && duration > TimeSpan.Zero)
        {
            total = (long)Math.Ceiling(track.Bandwidth * duration.TotalSeconds / 8);
        }
        return Math.Max(total, 0);
    }

    private static async Task<long?> ProbeSizeAsync(HttpClient http, Uri uri, long? rangeStart, long? rangeLength,
        CancellationToken ct)
    {
        try
        {
            using var request = new HttpRequestMessage(HttpMethod.Head, uri);
            if (rangeStart is { } start && rangeLength is { } length)
            {
                request.Headers.Range = new RangeHeaderValue(start, start + length - 1);
            }
            using var timeout = CancellationTokenSource.CreateLinkedTokenSource(ct);
            timeout.CancelAfter(TimeSpan.FromSeconds(8));
            using var response = await http.SendAsync(request, HttpCompletionOption.ResponseHeadersRead, timeout.Token);
            if (!response.IsSuccessStatusCode) return null;
            return rangeLength ?? response.Content.Headers.ContentLength;
        }
        catch (OperationCanceledException) when (ct.IsCancellationRequested)
        {
            throw;
        }
        catch
        {
            return null;
        }
    }
}
