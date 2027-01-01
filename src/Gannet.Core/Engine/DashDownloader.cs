using System.Net;
using System.Net.Http.Headers;
using System.Text;
using Gannet.Core.Networking;
using Gannet.Core.Security;

namespace Gannet.Core.Engine;

public sealed record DashPlan(
    Uri ManifestUri,
    DashRepresentation? Video,
    DashRepresentation? Audio,
    long TotalBytes,
    string Quality,
    TimeSpan Duration,
    string? ManifestText = null)
{
    public bool IsAudioOnly => Video is null;
}

public sealed class DashDownloader
{
    private readonly HttpClient _http;
    private readonly int _connections;
    private readonly RateLimiter? _limiter;
    private readonly IntegrityVerifier _verifier;
    private readonly Action<int, int, TimeSpan>? _reconnectAttempt;
    private volatile bool _preferCleanUrls;

    public DashDownloader(HttpClient http, int connections = 8, RateLimiter? limiter = null,
        IntegrityVerifier? verifier = null, Action<int, int, TimeSpan>? reconnectAttempt = null)
    {
        _http = http;
        _connections = Math.Clamp(connections, 1, 16);
        _limiter = limiter;
        _verifier = verifier ?? new IntegrityVerifier(new SafeFileGuard(), new MotwWriter());
        _reconnectAttempt = reconnectAttempt;
    }

    public static string ContainerExtension => ".mp4";
    public static string AudioExtension => ".m4a";

    public static async Task<DashPlan> PrepareAsync(HttpClient http, Uri manifestUri,
        string? videoId = null, string? audioId = null, CancellationToken ct = default,
        TimeSpan? probeBudget = null, string? cachedManifestText = null, bool audioOnly = false)
    {
        if (manifestUri.Scheme is not ("http" or "https"))
        {
            throw new InvalidOperationException("DASH URL must be http(s)");
        }
        var text = !string.IsNullOrWhiteSpace(cachedManifestText)
            ? cachedManifestText
            : await FetchTextAsync(http, manifestUri, ct);
        var manifest = DashManifestParser.Parse(text, manifestUri);

        var isAudioOnly = audioOnly || string.Equals(videoId, "audio", StringComparison.OrdinalIgnoreCase);
        if (isAudioOnly)
        {
            var audioTrack = SelectAudio(manifest, audioId)
                ?? throw new InvalidOperationException("No clear audio representation found in DASH manifest");
            EnsureMp4(audioTrack);
            var audioBytes = await ProbeAsync(http, audioTrack, manifest.Duration, ct, probeBudget);
            var label = audioTrack.Quality ?? (audioTrack.Bandwidth > 0 ? $"{audioTrack.Bandwidth / 1000} kbps Audio" : "Audio");
            return new DashPlan(manifestUri, null, audioTrack, audioBytes, label, manifest.Duration, text);
        }

        var video = SelectVideo(manifest, videoId);
        var audio = SelectAudio(manifest, audioId);
        EnsureMp4(video);
        if (audio is not null) EnsureMp4(audio);
        var total = await ProbeAsync(http, video, manifest.Duration, ct, probeBudget);
        if (audio is not null)
        {
            total += await ProbeAsync(http, audio, manifest.Duration, ct, probeBudget);
        }
        return new DashPlan(manifestUri, video, audio, total, video.Quality, manifest.Duration, text);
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
            ? Path.Combine(Path.GetTempPath(), "gannet-dash-" + Guid.NewGuid().ToString("N"))
            : workDirectory!;
        Directory.CreateDirectory(work);
        if (!string.IsNullOrWhiteSpace(plan.ManifestText))
        {
            var manifestPath = Path.Combine(work, "manifest.mpd");
            if (!File.Exists(manifestPath))
            {
                try { File.WriteAllText(manifestPath, plan.ManifestText); } catch { }
            }
        }
        var store = new StreamWorkStore(work);
        store.Prepare(Signature(plan));
        var isAudioOnly = plan.IsAudioOnly;
        // TASK 0.92 / AD-92-05: the audio-only temp target must carry the
        // FINAL target extension. DashMuxer.ExtractAudio selects libmp3lame
        // from the OUTPUT extension (DashMuxer.cs:162); a fixed ".m4a" temp
        // made it take the "-c:a copy" branch and move M4A bytes to a .mp3
        // target. No new converter — only the temp name is corrected.
        var audioTempName = targetPath.EndsWith(".mp3", StringComparison.OrdinalIgnoreCase)
            ? "output.mp3" : "output.m4a";
        var tempTarget = Path.Combine(work, isAudioOnly ? audioTempName : "output.mp4");
        var videoPartPaths = plan.Video is null ? new List<string>() : PartPaths(plan.Video, "v", work);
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
            if (isAudioOnly)
            {
                if (plan.Audio is null) throw new InvalidOperationException("DASH audio-only plan has no audio track");
                var onlyAudioPath = Path.Combine(work, "audio.m4a");
                using var aGate = new SemaphoreSlim(Math.Clamp(_connections, 1, 4));
                using var aLinkedCts = CancellationTokenSource.CreateLinkedTokenSource(ct);
                var aTasks = new List<Task>();
                var onlyAudioParts = AddTrackTasks(plan.Audio, onlyAudioPath, "a", aGate, aTasks, AddBytes, Report, aLinkedCts);
                try
                {
                    await Task.WhenAll(aTasks);
                }
                catch when (!ct.IsCancellationRequested)
                {
                    var failure = aTasks.FirstOrDefault(t => t.IsFaulted)?.Exception?.GetBaseException();
                    if (failure is not null) throw failure;
                    throw;
                }
                ct.ThrowIfCancellationRequested();
                Concatenate(onlyAudioPath, onlyAudioParts, ct);

                if (targetPath.EndsWith(".mp3", StringComparison.OrdinalIgnoreCase) && DashMuxer.CanExtractAudio())
                {
                    DashMuxer.ExtractAudio(onlyAudioPath, tempTarget);
                }
                else
                {
                    File.Copy(onlyAudioPath, tempTarget, overwrite: true);
                }
                var writtenAudio = await PublishAsync(tempTarget, targetPath, plan.ManifestUri, ct);
                progress?.Invoke(writtenAudio, writtenAudio);
                succeeded = true;
                return writtenAudio;
            }

            var videoPath = Path.Combine(work, "video.mp4");
            var audioPath = plan.Audio is null ? null : Path.Combine(work, "audio.m4a");
            using var gate = new SemaphoreSlim(Math.Clamp(_connections, 1, 4));
            using var linkedCts = CancellationTokenSource.CreateLinkedTokenSource(ct);
            var tasks = new List<Task>();
            var videoParts = AddTrackTasks(plan.Video!, videoPath, "v", gate, tasks, AddBytes, Report, linkedCts);
            var audioParts = plan.Audio is null || audioPath is null
                ? null
                : AddTrackTasks(plan.Audio, audioPath, "a", gate, tasks, AddBytes, Report, linkedCts);
            try
            {
                await Task.WhenAll(tasks);
            }
            catch when (!ct.IsCancellationRequested)
            {
                var failure = tasks.FirstOrDefault(t => t.IsFaulted)?.Exception?.GetBaseException();
                if (failure is not null) throw failure;
                throw;
            }
            ct.ThrowIfCancellationRequested();
            Concatenate(videoPath, videoParts, ct);
            if (audioPath is not null && audioParts is not null)
            {
                Concatenate(audioPath, audioParts, ct);
            }
            await Task.Run(() => DashMuxer.Mux(videoPath, audioPath, tempTarget), ct);
            var written = await PublishAsync(tempTarget, targetPath, plan.ManifestUri, ct);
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

    private async Task<long> PublishAsync(string stagedPath, string targetPath, Uri sourceUrl,
        CancellationToken ct)
    {
        var written = new FileInfo(stagedPath).Length;
        var finalization = await _verifier.FinalizeCompletedFileAsync(
            Path.GetDirectoryName(stagedPath)!, Path.GetDirectoryName(Path.GetFullPath(targetPath))!,
            stagedPath, targetPath, written, sourceUrl: sourceUrl,
            collisionPolicy: DestinationCollisionPolicy.Overwrite, ct: ct);
        if (!finalization.Succeeded)
            throw new IOException(finalization.Reason ?? finalization.ErrorCode ?? "DASH finalization failed.");
        return written;
    }

    private List<string> AddTrackTasks(DashRepresentation track, string targetPath, string prefix,
        SemaphoreSlim gate, List<Task> tasks, Action<long> add, Action report, CancellationTokenSource linkedCts)
    {
        var token = linkedCts.Token;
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
                    await gate.WaitAsync(token);
                    try
                    {
                        await DownloadPartWithRetryAsync(track.InitializationUri, null, null, initPath, add, report, token);
                        await Task.Delay(25, token);
                    }
                    catch
                    {
                        try { linkedCts.Cancel(); } catch { }
                        throw;
                    }
                    finally
                    {
                        gate.Release();
                    }
                }, token));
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
                await gate.WaitAsync(token);
                try
                {
                    await DownloadPartWithRetryAsync(segment.Uri, segment.RangeStart, segment.RangeLength, partPath,
                        add, report, token);
                    await Task.Delay(25, token);
                }
                catch
                {
                    try { linkedCts.Cancel(); } catch { }
                    throw;
                }
                finally
                {
                    gate.Release();
                }
            }, token));
        }
        return parts;
    }

    private async Task DownloadPartWithRetryAsync(Uri uri, long? rangeStart, long? rangeLength,
        string path, Action<long> add, Action report, CancellationToken ct)
    {
        const int maxAttempts = 8;
        Exception? last = null;
        for (var attempt = 0; attempt < maxAttempts; attempt++)
        {
            ct.ThrowIfCancellationRequested();
            try
            {
                await DownloadPartAsync(uri, rangeStart, rangeLength, path, add, report, ct);
                _reconnectAttempt?.Invoke(0, maxAttempts, TimeSpan.Zero);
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
                var isTransientRateLimit = ex is HttpRequestException hre &&
                    (hre.Message.Contains("503") || hre.Message.Contains("429") || hre.Message.Contains("500") || hre.Message.Contains("502") || hre.Message.Contains("504"));
                var delayMs = isTransientRateLimit
                    ? (int)Math.Min(16000, 1000 * Math.Pow(2, attempt) + Random.Shared.Next(100, 500))
                    : 250 * (attempt + 1);
                var delay = TimeSpan.FromMilliseconds(delayMs);
                if (attempt + 1 < maxAttempts)
                {
                    _reconnectAttempt?.Invoke(attempt + 2, maxAttempts, delay);
                }
                await Task.Delay(delay, ct);
            }
        }
        throw last ?? new IOException("DASH segment download failed");
    }

    private async Task DownloadPartAsync(Uri uri, long? rangeStart, long? rangeLength,
        string path, Action<long> add, Action report, CancellationToken ct)
    {
        var hasQuery = !string.IsNullOrEmpty(uri.Query);
        var cleanUri = hasQuery ? new Uri(uri.GetLeftPart(UriPartial.Path)) : uri;

        // If _preferCleanUrls is set or the host is known to serve segments under cookies (e.g. hotstar),
        // try the clean URL without query string first.
        var tryCleanFirst = hasQuery && (_preferCleanUrls || uri.Host.Contains("hotstar.com", StringComparison.OrdinalIgnoreCase));
        var primaryUri = tryCleanFirst ? cleanUri : uri;
        var secondaryUri = hasQuery ? (primaryUri == cleanUri ? uri : cleanUri) : null;

        HttpResponseMessage? response = null;
        try
        {
            response = await SendAsync(primaryUri, rangeStart, rangeLength, ct);
        }
        catch (HttpRequestException hre) when (secondaryUri is not null)
        {
            try
            {
                response = await SendAsync(secondaryUri, rangeStart, rangeLength, ct);
                if (secondaryUri == cleanUri) _preferCleanUrls = true;
            }
            catch
            {
                throw hre;
            }
        }

        if (response is not null && !response.IsSuccessStatusCode && secondaryUri is not null)
        {
            response.Dispose();
            try
            {
                response = await SendAsync(secondaryUri, rangeStart, rangeLength, ct);
                if (response.IsSuccessStatusCode && secondaryUri == cleanUri)
                {
                    _preferCleanUrls = true;
                }
            }
            catch
            {
                // Fall back to original response handling
            }
        }

        using (response)
        {
            if (response is null || !response.IsSuccessStatusCode)
            {
                var code = response is not null ? ((int)response.StatusCode).ToString() : "unknown";
                throw new HttpRequestException(
                    $"DASH request failed with {code} for {uri.GetLeftPart(UriPartial.Path)}");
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
                        var read = await StreamReadTimeout.ReadWithInactivityTimeoutAsync(source, chunk, ct);
                        if (read <= 0) break;
                        if (_limiter is not null) await _limiter.AcquireAsync(read, ct);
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
            .Append(plan.Video is null ? "-" : TrackSignature(plan.Video)).Append('|')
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
        HttpResponseMessage response;
        try
        {
            response = await http.GetAsync(uri, ct);
        }
        catch (HttpRequestException) when (!string.IsNullOrEmpty(uri.Query))
        {
            var cleanUri = new Uri(uri.GetLeftPart(UriPartial.Path));
            response = await http.GetAsync(cleanUri, ct);
        }

        if (!response.IsSuccessStatusCode && !string.IsNullOrEmpty(uri.Query))
        {
            response.Dispose();
            var cleanUri = new Uri(uri.GetLeftPart(UriPartial.Path));
            response = await http.GetAsync(cleanUri, ct);
        }

        using (response)
        {
            response.EnsureSuccessStatusCode();
            var text = await response.Content.ReadAsStringAsync(ct);
            if (text.Length > 4 * 1024 * 1024) throw new InvalidOperationException("DASH manifest is too large");
            return text;
        }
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
