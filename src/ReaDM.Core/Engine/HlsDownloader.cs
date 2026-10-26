using System.Collections.Concurrent;
using System.Net;
using System.Net.Http.Headers;
using System.Security.Cryptography;

namespace ReaDM.Core.Engine;

public sealed record HlsPlan(Uri ManifestUri, Uri MediaUri, HlsMedia Media, HlsMedia? Audio, long TotalBytes, string Variant);

public sealed class HlsDownloader
{
    private readonly HttpClient _http;
    private readonly int _connections;
    private readonly RateLimiter? _limiter;
    private readonly ConcurrentDictionary<string, Task<byte[]>> _keys = new(StringComparer.OrdinalIgnoreCase);

    public HlsDownloader(HttpClient http, int connections = 8, RateLimiter? limiter = null)
    {
        _http = http;
        _connections = Math.Clamp(connections, 1, 16);
        _limiter = limiter;
    }

    public static async Task<HlsPlan> PrepareAsync(HttpClient http, Uri manifestUri, string? audioUriText = null, CancellationToken ct = default)
    {
        if (manifestUri.Scheme is not ("http" or "https"))
            throw new InvalidOperationException("HLS URL must be http(s)");

        var text = await FetchTextAsync(http, manifestUri, ct);
        if (HlsPlaylist.IsMaster(text))
        {
            var variants = HlsPlaylist.ParseMaster(text, manifestUri);
            if (variants.Count == 0) throw new InvalidOperationException("HLS master playlist has no variants");
            Exception? last = null;
            foreach (var variant in variants.OrderByDescending(v => v.Bandwidth))
            {
                try
                {
                    var mediaText = await FetchTextAsync(http, variant.Uri, ct);
                    var media = HlsPlaylist.ParseMedia(mediaText, variant.Uri);
                    var total = await ProbeAsync(http, media, ct);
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
                            total += await ProbeAsync(http, audioMedia, ct);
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
        var singleTotal = await ProbeAsync(http, single, ct);
        HlsMedia? singleAudio = null;
        if (!string.IsNullOrWhiteSpace(audioUriText) && Uri.TryCreate(manifestUri, audioUriText, out var singleAudioUri))
        {
            try
            {
                var audioText = await FetchTextAsync(http, singleAudioUri, ct);
                singleAudio = HlsPlaylist.ParseMedia(audioText, singleAudioUri);
                singleTotal += await ProbeAsync(http, singleAudio, ct);
            }
            catch
            {
                // Continue with single video if audio fetch fails
            }
        }
        return new HlsPlan(manifestUri, manifestUri, single, singleAudio, singleTotal, "");
    }

    public static Task<HlsPlan> PrepareAsync(HttpClient http, Uri manifestUri, CancellationToken ct)
        => PrepareAsync(http, manifestUri, null, ct);

    public async Task<long> RunAsync(HlsPlan plan, string targetPath, Action<long, long>? progress,
        CancellationToken ct = default)
    {
        var directory = Path.GetDirectoryName(targetPath);
        if (!string.IsNullOrEmpty(directory)) Directory.CreateDirectory(directory);
        var work = Path.Combine(Path.GetTempPath(), "readm-hls-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(work);
        var tempTarget = targetPath + ".part";
        long downloaded = 0;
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

        try
        {
            using var gate = new SemaphoreSlim(_connections);

            if (plan.Audio is null)
            {
                await DownloadMediaTrackAsync(plan.Media, "v", work, tempTarget, gate,
                    p => Interlocked.Add(ref downloaded, p), Report, ct);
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
            File.Move(tempTarget, targetPath, overwrite: true);
            progress?.Invoke(written, written);
            return written;
        }
        catch
        {
            try { File.Delete(tempTarget); } catch { }
            throw;
        }
        finally
        {
            try { Directory.Delete(work, recursive: true); } catch { }
        }
    }

    private async Task DownloadMediaTrackAsync(HlsMedia media, string prefix, string work, string trackOutputPath,
        SemaphoreSlim gate, Action<long> onBytes, Action onReport, CancellationToken ct)
    {
        var tasks = new List<Task>();
        if (media.MapUri is { } mapUri)
        {
            var mapPath = Path.Combine(work, $"{prefix}_000000.init");
            var firstSequence = media.Segments.Count > 0 ? media.Segments[0].Sequence : 0;
            tasks.Add(DownloadPartAsync(mapUri, mapPath, media.MapRangeStart, media.MapRangeLength,
                media.MapKey, firstSequence, onBytes, ct));
        }
        for (var i = 0; i < media.Segments.Count; i++)
        {
            var index = i;
            var segment = media.Segments[i];
            var partPath = Path.Combine(work, $"{prefix}_{index + 1:D6}.seg");
            tasks.Add(Task.Run(async () =>
            {
                await gate.WaitAsync(ct);
                try
                {
                    await DownloadPartWithRetryAsync(segment, partPath,
                        p => { onBytes(p); onReport(); }, ct);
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

    public static string ContainerExtension(HlsMedia media, bool hasAudio = false) => (media.IsFmp4 || hasAudio) ? ".mp4" : ".ts";

    private async Task DownloadPartWithRetryAsync(HlsSegment segment, string path, Action<long> add, CancellationToken ct)
    {
        Exception? last = null;
        for (var attempt = 0; attempt < 3; attempt++)
        {
            ct.ThrowIfCancellationRequested();
            try
            {
                await DownloadPartAsync(segment.Uri, path, segment.RangeStart, segment.RangeLength, segment.Key,
                    segment.Sequence, add, ct);
                return;
            }
            catch (OperationCanceledException) { throw; }
            catch (HlsDrmException) { throw; }
            catch (Exception ex)
            {
                last = ex;
                try { File.Delete(path); } catch { }
                await Task.Delay(250 * (attempt + 1), ct);
            }
        }
        throw last ?? new IOException("HLS segment download failed");
    }

    private async Task DownloadPartAsync(Uri uri, string path, long? rangeStart, long? rangeLength, HlsKey? key,
        long sequence, Action<long> add, CancellationToken ct)
    {
        using var response = await SendAsync(uri, rangeStart, rangeLength, ct);
        response.EnsureSuccessStatusCode();
        byte[] payload;
        await using (var source = await response.Content.ReadAsStreamAsync(ct))
        await using (var buffer = new MemoryStream())
        {
            var chunk = new byte[81920];
            while (true)
            {
                var read = await source.ReadAsync(chunk, ct);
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
            await File.WriteAllBytesAsync(path, payload, ct);
        }
        catch
        {
            add(-counted);
            throw;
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

    private static async Task<long> ProbeAsync(HttpClient http, HlsMedia media, CancellationToken ct)
    {
        long total = 0;
        var probes = new List<(Uri Uri, long? Start, long? Length)>();
        if (media.MapUri is { } map) probes.Add((map, media.MapRangeStart, media.MapRangeLength));
        var sample = Math.Min(media.Segments.Count, 8);
        for (var i = 0; i < sample; i++)
        {
            var segment = media.Segments[i];
            probes.Add((segment.Uri, segment.RangeStart, segment.RangeLength));
        }
        long sampled = 0;
        var sampledCount = 0;
        foreach (var probe in probes)
        {
            ct.ThrowIfCancellationRequested();
            try
            {
                using var request = new HttpRequestMessage(HttpMethod.Head, probe.Uri);
                if (probe.Start is { } start && probe.Length is { } length)
                    request.Headers.Range = new RangeHeaderValue(start, start + length - 1);
                using var timeout = CancellationTokenSource.CreateLinkedTokenSource(ct);
                timeout.CancelAfter(TimeSpan.FromSeconds(8));
                using var response = await http.SendAsync(request, HttpCompletionOption.ResponseHeadersRead, timeout.Token);
                if (!response.IsSuccessStatusCode) continue;
                var declared = probe.Length ?? response.Content.Headers.ContentLength;
                if (declared is > 0)
                {
                    total += declared.Value;
                    sampled += declared.Value;
                    sampledCount++;
                }
            }
            catch (OperationCanceledException) when (ct.IsCancellationRequested) { throw; }
            catch { }
        }
        if (sampledCount > 0 && media.Segments.Count > sample)
        {
            var average = sampled / Math.Max(sampledCount, 1);
            total += average * (media.Segments.Count - sample);
        }
        return total;
    }
}
