using System.Net;
using System.Net.Http.Headers;
using System.Text;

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
        string? videoId = null, string? audioId = null, CancellationToken ct = default,
        TimeSpan? probeBudget = null)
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
        var total = await ProbeAsync(http, video, manifest.Duration, ct, probeBudget);
        if (audio is not null)
        {
            total += await ProbeAsync(http, audio, manifest.Duration, ct, probeBudget);
        }
        return new DashPlan(manifestUri, video, audio, total, video.Quality, manifest.Duration);
    }

    public Task<long> RunAsync(DashPlan plan, string targetPath, Action<long, long>? progress,
        CancellationToken ct = default)
        => RunAsync(plan, targetPath, progress, null, ct);

    // A caller-supplied work directory makes the run resumable: completed
    // init/segment parts are written atomically and survive a pause or an app
    // restart, so a later run against the same directory reuses them.
    public async Task<long> RunAsync(DashPlan plan, string targetPath, Action<long, long>? progress,
        string? workDirectory, CancellationToken ct = default)
    {
        var directory = Path.GetDirectoryName(targetPath);
        if (!string.IsNullOrEmpty(directory)) Directory.CreateDirectory(directory);
        var ownsWork = string.IsNullOrWhiteSpace(workDirectory);
        var work = ownsWork
            ? Path.Combine(Path.GetTempPath(), "readm-dash-" + Guid.NewGuid().ToString("N"))
            : workDirectory!;
        Directory.CreateDirectory(work);
        var store = new StreamWorkStore(work);
        store.Prepare(Signature(plan));
        var tempTarget = Path.Combine(work, "output.mp4");
        var videoPartPaths = PartPaths(plan.Video, "v", work);
        var audioPartPaths = plan.Audio is null ? new List<string>() : PartPaths(plan.Audio, "a", work);
        long downloaded = store.Seed(videoPartPaths.Concat(audioPartPaths));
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

        Report();
        var succeeded = false;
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
            succeeded = true;
            return written;
        }
        catch
        {
            StreamWorkStore.DeleteFile(tempTarget);
            throw;
        }
        finally
        {
            // A caller-owned directory is kept on failure so the next run can
            // resume from the completed parts; a throwaway directory never is.
            if (ownsWork || succeeded) StreamWorkStore.DeleteDirectory(work);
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
            if (!StreamWorkStore.IsUsablePart(initPath))
            {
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
        }
        for (var i = 0; i < track.Segments.Count; i++)
        {
            var index = i;
            var segment = track.Segments[index];
            var partPath = Path.Combine(partDirectory, $"{index + 1:D6}.seg");
            parts.Add(partPath);
            if (StreamWorkStore.IsUsablePart(partPath)) continue;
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
                StreamWorkStore.DeleteFile(path);
                StreamWorkStore.DeleteFile(StreamWorkStore.TempPath(path));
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
        var temp = StreamWorkStore.TempPath(path);
        try
        {
            await using (var output = new FileStream(temp, FileMode.Create, FileAccess.Write, FileShare.None))
            {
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
            File.Move(temp, path, overwrite: true);
        }
        catch
        {
            StreamWorkStore.DeleteFile(temp);
            throw;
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

    private static List<string> PartPaths(DashRepresentation track, string prefix, string work)
    {
        var partDirectory = Path.Combine(work, prefix + "-parts");
        var parts = new List<string>();
        if (track.InitializationUri is not null)
        {
            parts.Add(Path.Combine(partDirectory, "000000.init"));
        }
        for (var i = 0; i < track.Segments.Count; i++)
        {
            parts.Add(Path.Combine(partDirectory, $"{i + 1:D6}.seg"));
        }
        return parts;
    }

    // Signed segment URLs rotate their query strings while the media behind
    // them stays the same, so the signature uses paths only. Any change in
    // representation, segment count, init or boundary segments invalidates
    // the saved parts.
    private static string Signature(DashPlan plan)
    {
        var builder = new StringBuilder("dash1|");
        builder.Append(plan.ManifestUri.GetLeftPart(UriPartial.Path)).Append('|')
            .Append(TrackSignature(plan.Video)).Append('|')
            .Append(plan.Audio is null ? "-" : TrackSignature(plan.Audio));
        return builder.ToString();
    }

    private static string TrackSignature(DashRepresentation track)
    {
        var first = track.Segments.Count > 0 ? track.Segments[0].Uri.GetLeftPart(UriPartial.Path) : "-";
        var last = track.Segments.Count > 0 ? track.Segments[^1].Uri.GetLeftPart(UriPartial.Path) : "-";
        var init = track.InitializationUri?.GetLeftPart(UriPartial.Path) ?? "-";
        return $"{track.Id}:{track.Segments.Count}:{init}:{first}:{last}";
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
        CancellationToken ct, TimeSpan? probeBudget = null)
    {
        var probes = new List<SegmentSizeProbe.Probe>(track.Segments.Count + 1);
        if (track.InitializationUri is { } init) probes.Add(new(init, null, null));
        foreach (var segment in track.Segments)
        {
            probes.Add(new(segment.Uri, segment.RangeStart, segment.RangeLength));
        }
        var total = await SegmentSizeProbe.MeasureAsync(http, probes, ct, probeBudget);
        if (total <= 0 && track.Bandwidth > 0 && duration > TimeSpan.Zero)
        {
            total = (long)Math.Ceiling(track.Bandwidth * duration.TotalSeconds / 8);
        }
        return Math.Max(total, 0);
    }
}
