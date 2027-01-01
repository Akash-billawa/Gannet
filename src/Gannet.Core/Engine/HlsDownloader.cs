using System.Collections.Concurrent;
using System.Net;
using System.Net.Http.Headers;
using System.Security.Cryptography;
using System.Text;
using Gannet.Core.Networking;
using Gannet.Core.Security;

namespace Gannet.Core.Engine;

public sealed record HlsPlan(
    Uri ManifestUri,
    Uri MediaUri,
    HlsMedia Media,
    HlsMedia? Audio,
    long TotalBytes,
    string Variant,
    bool IsAudioOnly = false);

public sealed class HlsDownloader
{
    private readonly HttpClient _http;
    private readonly int _connections;
    private readonly RateLimiter? _limiter;
    private readonly IntegrityVerifier _verifier;
    private readonly Action<int, int, TimeSpan>? _reconnectAttempt;
    private readonly ConcurrentDictionary<string, Task<byte[]>> _keys = new(StringComparer.OrdinalIgnoreCase);

    public HlsDownloader(HttpClient http, int connections = 8, RateLimiter? limiter = null,
        IntegrityVerifier? verifier = null, Action<int, int, TimeSpan>? reconnectAttempt = null)
    {
        _http = http;
        _connections = Math.Clamp(connections, 1, 16);
        _limiter = limiter;
        _verifier = verifier ?? new IntegrityVerifier(new SafeFileGuard(), new MotwWriter());
        _reconnectAttempt = reconnectAttempt;
    }

    public static async Task<HlsPlan> PrepareAsync(HttpClient http, Uri manifestUri, string? audioUriText = null, CancellationToken ct = default, TimeSpan? probeBudget = null, bool audioOnly = false, string? preferredVariantUri = null)
    {
        if (manifestUri.Scheme is not ("http" or "https"))
            throw new InvalidOperationException("HLS URL must be http(s)");

        var isAudioOnly = audioOnly || string.Equals(audioUriText, "audio", StringComparison.OrdinalIgnoreCase);
        var text = await FetchTextAsync(http, manifestUri, ct);
        if (HlsPlaylist.IsMaster(text))
        {
            if (isAudioOnly)
            {
                var audioUris = HlsPlaylist.ParseAudioPlaylists(text, manifestUri);
                if (audioUris.Count > 0)
                {
                    var audioUri = audioUris[0];
                    var audioText = await FetchTextAsync(http, audioUri, ct);
                    var audioMedia = HlsPlaylist.ParseMedia(audioText, audioUri);
                    var audioTotal = await ProbeAsync(http, audioMedia, ct, probeBudget);
                    return new HlsPlan(manifestUri, audioUri, audioMedia, null, audioTotal, "Audio", IsAudioOnly: true);
                }
            }

            var variants = HlsPlaylist.ParseMaster(text, manifestUri);
            if (variants.Count == 0) throw new InvalidOperationException("HLS master playlist has no variants");
            // An explicit picker selection (the variant URI stored on the row)
            // wins; otherwise the existing highest-bandwidth default applies.
            Uri? preferred = null;
            if (!string.IsNullOrWhiteSpace(preferredVariantUri))
                Uri.TryCreate(manifestUri, preferredVariantUri, out preferred);
            var ordered = preferred is null
                ? variants.OrderByDescending(v => v.Bandwidth)
                : variants.OrderByDescending(v => v.Uri == preferred).ThenByDescending(v => v.Bandwidth);
            Exception? last = null;
            foreach (var variant in ordered)
            {
                try
                {
                    var mediaText = await FetchTextAsync(http, variant.Uri, ct);
                    var media = HlsPlaylist.ParseMedia(mediaText, variant.Uri);
                    var total = await ProbeAsync(http, media, ct, probeBudget);
                    var label = variant.Resolution.Length > 0 ? variant.Resolution : $"{variant.Bandwidth / 1000} kbps";

                    HlsMedia? audioMedia = null;
                    var resolvedAudioUri = variant.AudioUri;
                    if (resolvedAudioUri is null && !string.IsNullOrWhiteSpace(audioUriText) && Uri.TryCreate(manifestUri, audioUriText, out var parsedAudioUri))
                    {
                        resolvedAudioUri = parsedAudioUri;
                    }

                    if (resolvedAudioUri is not null)
                    {
                        try
                        {
                            var audioText = await FetchTextAsync(http, resolvedAudioUri, ct);
                            audioMedia = HlsPlaylist.ParseMedia(audioText, resolvedAudioUri);
                            total += await ProbeAsync(http, audioMedia, ct, probeBudget);
                        }
                        catch
                        {
                            // If audio fails to probe, proceed with video alone
                        }
                    }

                    return new HlsPlan(manifestUri, variant.Uri, media, audioMedia, total, label);
                }
                catch (HlsDrmException) { throw; }
                catch (Exception ex)
                {
                    last = ex;
                }
            }
            throw last ?? new InvalidOperationException("HLS variants could not be parsed");
        }

        var single = HlsPlaylist.ParseMedia(text, manifestUri);
        var singleTotal = await ProbeAsync(http, single, ct, probeBudget);
        HlsMedia? singleAudio = null;
        if (!string.IsNullOrWhiteSpace(audioUriText) && Uri.TryCreate(manifestUri, audioUriText, out var singleAudioUri))
        {
            try
            {
                var audioText = await FetchTextAsync(http, singleAudioUri, ct);
                singleAudio = HlsPlaylist.ParseMedia(audioText, singleAudioUri);
                singleTotal += await ProbeAsync(http, singleAudio, ct, probeBudget);
            }
            catch
            {
                // Continue with single video if audio fetch fails
            }
        }
        return new HlsPlan(manifestUri, manifestUri, single, singleAudio, singleTotal, "", IsAudioOnly: isAudioOnly);
    }

    public static Task<HlsPlan> PrepareAsync(HttpClient http, Uri manifestUri, CancellationToken ct)
        => PrepareAsync(http, manifestUri, null, ct);

    public Task<long> RunAsync(HlsPlan plan, string targetPath, Action<long, long>? progress,
        CancellationToken ct = default)
        => RunAsync(plan, targetPath, progress, null, ct);

    // A caller-supplied work directory makes the run resumable: completed
    // segments are written atomically and survive a pause or an app restart,
    // so a later run against the same directory reuses them. Without one the
    // run keeps the original throwaway-temp behaviour.
    public async Task<long> RunAsync(HlsPlan plan, string targetPath, Action<long, long>? progress,
        string? workDirectory, CancellationToken ct = default, bool allowRemux = true)
    {
        // A transport stream cannot simply be renamed to .mp4: it is remuxed
        // into ISO-BMFF after the segments are assembled. Fail before touching
        // the network when the remuxer is unavailable so the row errors
        // immediately instead of downloading a stream that cannot be finished.
        var tsToMp4 = WantsTsToMp4(plan, targetPath);
        if (tsToMp4 && (!allowRemux || !DashMuxer.CanRemuxToMp4()))
        {
            throw new InvalidOperationException(DashMuxer.FfmpegRequiredMessage);
        }

        var directory = Path.GetDirectoryName(targetPath);
        if (!string.IsNullOrEmpty(directory)) Directory.CreateDirectory(directory);
        var ownsWork = string.IsNullOrWhiteSpace(workDirectory);
        var work = ownsWork
            ? Path.Combine(Path.GetTempPath(), "gannet-hls-" + Guid.NewGuid().ToString("N"))
            : workDirectory!;
        Directory.CreateDirectory(work);
        var store = new StreamWorkStore(work);
        store.Prepare(Signature(plan));
        var tempTarget = targetPath + ".part";
        long downloaded = store.Seed(PartPaths(plan, work));
        var total = plan.TotalBytes;
        var reportGate = 0L;
        void Report()
        {
            if (progress is null) return;
            var now = Environment.TickCount64;
            var previous = Interlocked.Read(ref reportGate);
            if (now - previous < 100) return;
            Interlocked.Exchange(ref reportGate, now);
            progress(Interlocked.Read(ref downloaded), total);
        }

        Report();
        var succeeded = false;
        try
        {
            using var gate = new SemaphoreSlim(Math.Clamp(_connections, 1, 4));

            if (plan.IsAudioOnly)
            {
                var isMp3Target = targetPath.EndsWith(".mp3", StringComparison.OrdinalIgnoreCase);
                var intermediate = isMp3Target
                    ? Path.Combine(work, "audio_raw" + (plan.Media.IsFmp4 ? ".m4a" : ".aac"))
                    : tempTarget;
                await DownloadMediaTrackAsync(plan.Media, "a", work, intermediate, gate,
                    p => Interlocked.Add(ref downloaded, p), Report, ct);
                ct.ThrowIfCancellationRequested();
                if (isMp3Target && DashMuxer.CanExtractAudio())
                {
                    // TASK 0.92 / AD-92-05: tempTarget is "<target>.part",
                    // whose extension is not ".mp3", so DashMuxer.ExtractAudio
                    // could not select an output format (ffmpeg exit -22).
                    // Convert into a real ".mp3" temp, then hand the standard
                    // .part temp back to the existing final-move path (:228).
                    var mp3Temp = Path.Combine(work, "audio_converted.mp3");
                    DashMuxer.ExtractAudio(intermediate, mp3Temp);
                    File.Move(mp3Temp, tempTarget, overwrite: true);
                }
                else if (isMp3Target)
                {
                    File.Copy(intermediate, tempTarget, overwrite: true);
                }
            }
            else if (plan.Audio is null)
            {
                if (tsToMp4)
                {
                    var assembled = Path.Combine(work, "video.ts");
                    try
                    {
                        await DownloadMediaTrackAsync(plan.Media, "v", work, assembled, gate,
                            p => Interlocked.Add(ref downloaded, p), Report, ct);
                        ct.ThrowIfCancellationRequested();
                        await Task.Run(() => DashMuxer.RemuxToMp4(assembled, tempTarget, allowRemux), ct);
                    }
                    finally
                    {
                        // The segments stay resumable; the assembled TS is a
                        // derived file and is rebuilt on the next attempt.
                        StreamWorkStore.DeleteFile(assembled);
                    }
                }
                else
                {
                    await DownloadMediaTrackAsync(plan.Media, "v", work, tempTarget, gate,
                        p => Interlocked.Add(ref downloaded, p), Report, ct);
                }
            }
            else
            {
                var videoPath = Path.Combine(work, "video.mp4");
                var audioPath = Path.Combine(work, "audio.m4a");
                await Task.WhenAll(
                    DownloadMediaTrackAsync(plan.Media, "v", work, videoPath, gate,
                        p => Interlocked.Add(ref downloaded, p), Report, ct),
                    DownloadMediaTrackAsync(plan.Audio, "a", work, audioPath, gate,
                        p => Interlocked.Add(ref downloaded, p), Report, ct)
                );
                ct.ThrowIfCancellationRequested();
                await Task.Run(() => DashMuxer.Mux(videoPath, audioPath, tempTarget), ct);
            }

            var written = new FileInfo(tempTarget).Length;
            var targetRoot = Path.GetDirectoryName(Path.GetFullPath(targetPath))!;
            var finalization = await _verifier.FinalizeCompletedFileAsync(
                targetRoot, tempTarget, targetPath, written, sourceUrl: plan.ManifestUri,
                collisionPolicy: DestinationCollisionPolicy.Overwrite, ct: ct);
            if (!finalization.Succeeded)
                throw new IOException(finalization.Reason ?? finalization.ErrorCode ?? "HLS finalization failed.");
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

    private async Task DownloadMediaTrackAsync(HlsMedia media, string prefix, string work, string trackOutputPath,
        SemaphoreSlim gate, Action<long> onBytes, Action onReport, CancellationToken ct)
    {
        var tasks = new List<Task>();
        if (media.MapUri is { } mapUri)
        {
            var mapPath = Path.Combine(work, $"{prefix}_000000.init");
            if (!StreamWorkStore.IsUsablePart(mapPath))
            {
                var firstSequence = media.Segments.Count > 0 ? media.Segments[0].Sequence : 0;
                tasks.Add(DownloadPartAsync(mapUri, mapPath, media.MapRangeStart, media.MapRangeLength,
                    media.MapKey, firstSequence, onBytes, ct));
            }
        }
        for (var i = 0; i < media.Segments.Count; i++)
        {
            var index = i;
            var segment = media.Segments[i];
            var partPath = Path.Combine(work, $"{prefix}_{index + 1:D6}.seg");
            if (StreamWorkStore.IsUsablePart(partPath)) continue;
            tasks.Add(Task.Run(async () =>
            {
                await gate.WaitAsync(ct);
                try
                {
                    await DownloadPartWithRetryAsync(segment, partPath,
                        p => { onBytes(p); onReport(); }, ct);
                    await Task.Delay(25, ct);
                }
                finally
                {
                    gate.Release();
                }
            }, ct));
        }
        await Task.WhenAll(tasks);

        await using var output = new FileStream(trackOutputPath, FileMode.Create, FileAccess.Write, FileShare.None);
        if (media.MapUri is not null)
        {
            var mapPath = Path.Combine(work, $"{prefix}_000000.init");
            await using var map = File.OpenRead(mapPath);
            await map.CopyToAsync(output, ct);
        }
        for (var i = 0; i < media.Segments.Count; i++)
        {
            var partPath = Path.Combine(work, $"{prefix}_{i + 1:D6}.seg");
            await using var part = File.OpenRead(partPath);
            await part.CopyToAsync(output, ct);
        }
    }

    // TASK 0.93 (F15): rolling recording of a LIVE media playlist. One bounded
    // GET per refresh, new segments appended in sequence order to a single
    // output file, AES-128 keys and byte ranges handled by the same segment
    // downloader the finite path uses. Stops on cancellation (Stop & Save), on
    // EXT-X-ENDLIST, or at maxDuration. No muxer, no new download path.
    public async Task<LiveRecordingResult> RecordLiveAsync(
        Uri mediaPlaylistUri, string targetPath, TimeSpan refreshInterval,
        TimeSpan maxDuration, Action<long, long>? progress, CancellationToken ct = default)
    {
        if (mediaPlaylistUri.Scheme is not ("http" or "https"))
            throw new InvalidOperationException("HLS URL must be http(s)");
        if (refreshInterval < TimeSpan.FromSeconds(1)) refreshInterval = TimeSpan.FromSeconds(1);
        var directory = Path.GetDirectoryName(Path.GetFullPath(targetPath));
        if (!string.IsNullOrEmpty(directory)) Directory.CreateDirectory(directory);
        var work = Path.Combine(Path.GetTempPath(), "gannet-dvr-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(work);

        var started = DateTimeOffset.UtcNow;
        var deadline = maxDuration > TimeSpan.Zero ? started + maxDuration : DateTimeOffset.MaxValue;
        var visited = new HashSet<long>();
        var lastMap = "";
        long bytes = 0;
        var segments = 0;
        var stop = "user_stop";
        var cancelled = false;
        try
        {
            await using var output = new FileStream(targetPath, FileMode.Create, FileAccess.Write, FileShare.Read);
            while (!ct.IsCancellationRequested)
            {
                if (DateTimeOffset.UtcNow >= deadline) { stop = "max_duration"; break; }
                string text;
                try
                {
                    text = await FetchTextAsync(_http, mediaPlaylistUri, ct).ConfigureAwait(false);
                }
                catch (OperationCanceledException) { cancelled = true; break; }
                catch
                {
                    // A transient playlist failure does not end the recording.
                    await DelayAsync(refreshInterval, ct).ConfigureAwait(false);
                    if (ct.IsCancellationRequested) { cancelled = true; break; }
                    continue;
                }

                HlsMedia media;
                try
                {
                    media = HlsPlaylist.ParseMedia(text, mediaPlaylistUri);
                }
                catch (HlsDrmException) { throw; }
                catch
                {
                    await DelayAsync(refreshInterval, ct).ConfigureAwait(false);
                    if (ct.IsCancellationRequested) { cancelled = true; break; }
                    continue;
                }

                if (media.MapUri is { } mapUri && !string.Equals(mapUri.ToString(), lastMap, StringComparison.Ordinal))
                {
                    var mapPart = Path.Combine(work, "init");
                    try
                    {
                        await DownloadPartWithRetryAsync(
                            new HlsSegment(mapUri, 0, media.MapRangeStart, media.MapRangeLength, media.MapKey),
                            mapPart, _ => { }, ct).ConfigureAwait(false);
                        bytes += await AppendAsync(output, mapPart, ct).ConfigureAwait(false);
                        lastMap = mapUri.ToString();
                    }
                    catch (OperationCanceledException) { cancelled = true; }
                    catch { /* init segment rotated away; try again next refresh */ }
                    finally { StreamWorkStore.DeleteFile(mapPart); }
                    if (cancelled) break;
                }

                foreach (var segment in media.Segments.OrderBy(s => s.Sequence))
                {
                    if (!visited.Add(segment.Sequence)) continue;
                    var part = Path.Combine(work, $"seg_{segment.Sequence:D10}");
                    try
                    {
                        await DownloadPartWithRetryAsync(segment, part, _ => { }, ct).ConfigureAwait(false);
                        bytes += await AppendAsync(output, part, ct).ConfigureAwait(false);
                        segments++;
                        progress?.Invoke(bytes, 0);
                    }
                    catch (OperationCanceledException) { cancelled = true; }
                    catch { /* segment left the live window before it could be fetched */ }
                    finally { StreamWorkStore.DeleteFile(part); }
                    if (cancelled) break;
                }
                if (cancelled) break;

                if (text.Contains("#EXT-X-ENDLIST", StringComparison.OrdinalIgnoreCase))
                {
                    stop = "playlist_ended";
                    break;
                }
                await DelayAsync(refreshInterval, ct).ConfigureAwait(false);
                if (ct.IsCancellationRequested) { cancelled = true; break; }
            }
            await output.FlushAsync(CancellationToken.None).ConfigureAwait(false);
        }
        finally
        {
            try { Directory.Delete(work, true); } catch { }
        }
        if (cancelled || ct.IsCancellationRequested) stop = "user_stop";
        return new LiveRecordingResult(bytes, segments, stop, DateTimeOffset.UtcNow - started, targetPath);
    }

    private static async Task<long> AppendAsync(FileStream output, string path, CancellationToken ct)
    {
        await using var input = File.OpenRead(path);
        await input.CopyToAsync(output, ct).ConfigureAwait(false);
        return input.Length;
    }

    private static async Task DelayAsync(TimeSpan delay, CancellationToken ct)
    {
        try { await Task.Delay(delay, ct).ConfigureAwait(false); }
        catch (OperationCanceledException) { }
    }

    public static string ContainerExtension(HlsMedia media, bool hasAudio = false, bool preferMp4 = false, bool isAudioOnly = false) =>
        isAudioOnly
            ? (media.IsFmp4 ? ".m4a" : ".aac")
            : ((media.IsFmp4 || hasAudio || preferMp4) ? ".mp4" : ".ts");

    private static bool WantsTsToMp4(HlsPlan plan, string targetPath) =>
        plan.Audio is null
        && !plan.Media.IsFmp4
        && string.Equals(Path.GetExtension(targetPath), ".mp4", StringComparison.OrdinalIgnoreCase);

    private static List<string> PartPaths(HlsPlan plan, string work)
    {
        var parts = new List<string>();
        AddTrackParts(plan.Media, "v", work, parts);
        if (plan.Audio is not null) AddTrackParts(plan.Audio, "a", work, parts);
        return parts;
    }

    private static void AddTrackParts(HlsMedia media, string prefix, string work, List<string> parts)
    {
        if (media.MapUri is not null) parts.Add(Path.Combine(work, $"{prefix}_000000.init"));
        for (var i = 0; i < media.Segments.Count; i++)
        {
            parts.Add(Path.Combine(work, $"{prefix}_{i + 1:D6}.seg"));
        }
    }

    // The signature ignores query strings because signed segment URLs rotate
    // while the underlying media stays the same. Any change in track shape or
    // in the first/last segment path invalidates the saved parts.
    private static string Signature(HlsPlan plan)
    {
        var builder = new StringBuilder("hls1|");
        builder.Append(plan.MediaUri.GetLeftPart(UriPartial.Path)).Append('|')
            .Append(plan.Media.Segments.Count).Append('|')
            .Append(plan.Media.MapUri?.GetLeftPart(UriPartial.Path) ?? "-");
        AppendEdges(builder, plan.Media);
        if (plan.Audio is null)
        {
            builder.Append("|a0");
        }
        else
        {
            builder.Append("|a1|").Append(plan.Audio.Segments.Count).Append('|')
                .Append(plan.Audio.MapUri?.GetLeftPart(UriPartial.Path) ?? "-");
            AppendEdges(builder, plan.Audio);
        }
        return builder.ToString();
    }

    private static void AppendEdges(StringBuilder builder, HlsMedia media)
    {
        if (media.Segments.Count == 0) return;
        var first = media.Segments[0];
        var last = media.Segments[^1];
        builder.Append('|').Append(first.Sequence).Append('|').Append(first.Uri.GetLeftPart(UriPartial.Path))
            .Append('|').Append(last.Sequence).Append('|').Append(last.Uri.GetLeftPart(UriPartial.Path));
    }

    private async Task DownloadPartWithRetryAsync(HlsSegment segment, string path, Action<long> add, CancellationToken ct)
    {
        const int maxAttempts = 6;
        Exception? last = null;
        for (var attempt = 0; attempt < maxAttempts; attempt++)
        {
            ct.ThrowIfCancellationRequested();
            try
            {
                await DownloadPartAsync(segment.Uri, path, segment.RangeStart, segment.RangeLength, segment.Key,
                    segment.Sequence, add, ct);
                _reconnectAttempt?.Invoke(0, maxAttempts, TimeSpan.Zero);
                return;
            }
            catch (OperationCanceledException) { throw; }
            catch (HlsDrmException) { throw; }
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
        throw last ?? new IOException("HLS segment download failed");
    }

    private async Task DownloadPartAsync(Uri uri, string path, long? rangeStart, long? rangeLength, HlsKey? key,
        long sequence, Action<long> add, CancellationToken ct)
    {
        var hasQuery = !string.IsNullOrEmpty(uri.Query);
        var cleanUri = hasQuery ? new Uri(uri.GetLeftPart(UriPartial.Path)) : uri;
        var secondaryUri = hasQuery ? cleanUri : null;

        HttpResponseMessage? response = null;
        try
        {
            response = await SendAsync(uri, rangeStart, rangeLength, ct);
        }
        catch (HttpRequestException hre) when (secondaryUri is not null)
        {
            try
            {
                response = await SendAsync(secondaryUri, rangeStart, rangeLength, ct);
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
            }
            catch
            {
                // Fall back
            }
        }

        using (response)
        {
            if (response is null || !response.IsSuccessStatusCode)
            {
                var code = response is not null ? ((int)response.StatusCode).ToString() : "unknown";
                throw new HttpRequestException($"HLS request failed with {code} for {uri.GetLeftPart(UriPartial.Path)}");
            }
            byte[] payload;
        await using (var source = await response.Content.ReadAsStreamAsync(ct))
        await using (var buffer = new MemoryStream())
        {
            var chunk = new byte[81920];
            while (true)
            {
                var read = await StreamReadTimeout.ReadWithInactivityTimeoutAsync(source, chunk, ct);
                if (read <= 0) break;
                if (_limiter is not null) await _limiter.AcquireAsync(read, ct);
                buffer.Write(chunk, 0, read);
            }
            payload = buffer.ToArray();
        }
        long counted = payload.Length;
        add(counted);
        try
        {
            if (key is not null)
            {
                var keyBytes = await ResolveKeyAsync(key, ct);
                payload = Decrypt(payload, keyBytes, key.Iv ?? SequenceIv(sequence));
            }
            await StreamWorkStore.WritePartAsync(path, payload, ct);
        }
        catch
        {
            add(-counted);
            throw;
        }
        }
    }

    private async Task<HttpResponseMessage> SendAsync(Uri uri, long? rangeStart, long? rangeLength, CancellationToken ct)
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
            throw new HttpRequestException($"HLS request failed with {(int)response.StatusCode}");
        }
        return response;
    }

    private Task<byte[]> ResolveKeyAsync(HlsKey key, CancellationToken ct)
    {
        if (key.Uri is null) throw new HlsDrmException("AES-128 key has no URI");
        var id = key.Uri.AbsoluteUri;
        return _keys.GetOrAdd(id, _ => FetchKeyAsync(key.Uri, ct));
    }

    private async Task<byte[]> FetchKeyAsync(Uri uri, CancellationToken ct)
    {
        using var response = await _http.GetAsync(uri, ct);
        response.EnsureSuccessStatusCode();
        var bytes = await response.Content.ReadAsByteArrayAsync(ct);
        if (bytes.Length != 16) throw new HlsDrmException("unsupported HLS key length");
        return bytes;
    }

    private static byte[] Decrypt(byte[] payload, byte[] key, byte[] iv)
    {
        using var aes = Aes.Create();
        aes.Key = key;
        aes.IV = iv;
        aes.Mode = CipherMode.CBC;
        aes.Padding = PaddingMode.PKCS7;
        using var decryptor = aes.CreateDecryptor();
        return decryptor.TransformFinalBlock(payload, 0, payload.Length);
    }

    private static byte[] SequenceIv(long sequence)
    {
        var iv = new byte[16];
        BitConverter.GetBytes(sequence).Reverse().ToArray().CopyTo(iv, 8);
        return iv;
    }

    private static async Task<string> FetchTextAsync(HttpClient http, Uri uri, CancellationToken ct)
    {
        using var response = await http.GetAsync(uri, ct);
        response.EnsureSuccessStatusCode();
        var text = await response.Content.ReadAsStringAsync(ct);
        if (text.Length > 4 * 1024 * 1024) throw new InvalidOperationException("HLS playlist is too large");
        return text;
    }

    private static Task<long> ProbeAsync(HttpClient http, HlsMedia media, CancellationToken ct,
        TimeSpan? probeBudget = null)
    {
        var probes = new List<SegmentSizeProbe.Probe>(media.Segments.Count + 1);
        if (media.MapUri is { } map) probes.Add(new(map, media.MapRangeStart, media.MapRangeLength));
        foreach (var segment in media.Segments)
        {
            probes.Add(new(segment.Uri, segment.RangeStart, segment.RangeLength));
        }
        return SegmentSizeProbe.MeasureAsync(http, probes, ct, probeBudget);
    }
}
