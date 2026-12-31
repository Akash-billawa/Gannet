using System.Net;
using System.Net.Http.Headers;

namespace Gannet.Core.Engine;

// TASK 0.93 (F15): rolling recording of a LIVE DASH stream (dynamic MPD).
//
// One bounded MPD re-read per refresh. The manifest's sliding window is
// enumerated with the shipped DashManifestParser (allowDynamic), and only
// segments whose address identity (Number/Time) is new are appended, in
// order, to one fragmented-MP4 output. Video and audio are recorded as two
// fMP4 tracks and muxed ONCE at Stop & Save through the existing DashMuxer;
// if muxing is unavailable the video track is kept and the result says so.
//
// Limits (also disclosed in DvrFacts.HonestLimitsDisclosure): the selected
// video rendition and default audio rendition are frozen at start (no
// mid-capture switching), only the first Period is recorded, dynamic MPDs
// need an explicit SegmentTimeline (r>=0) or SegmentList window, and DRM is
// refused. No new parser bypass, no new muxer, no new download row.
public sealed class DashLiveRecorder
{
    private readonly HttpClient _http;

    public DashLiveRecorder(HttpClient http) => _http = http;

    public async Task<LiveRecordingResult> RecordLiveAsync(
        Uri manifestUri, string targetPath, string? videoId, string? audioId,
        TimeSpan refreshInterval, TimeSpan maxDuration,
        Action<long, long>? progress, CancellationToken ct = default)
    {
        if (manifestUri.Scheme is not ("http" or "https"))
            throw new InvalidOperationException("DASH URL must be http(s)");
        if (refreshInterval < TimeSpan.FromSeconds(1)) refreshInterval = TimeSpan.FromSeconds(1);
        var directory = Path.GetDirectoryName(Path.GetFullPath(targetPath));
        if (!string.IsNullOrEmpty(directory)) Directory.CreateDirectory(directory);
        var work = Path.Combine(Path.GetTempPath(), "gannet-dash-dvr-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(work);
        var audioPath = Path.Combine(work, "audio.mp4");

        var started = DateTimeOffset.UtcNow;
        var deadline = maxDuration > TimeSpan.Zero ? started + maxDuration : DateTimeOffset.MaxValue;
        var seenVideo = new HashSet<string>(StringComparer.Ordinal);
        var seenAudio = new HashSet<string>(StringComparer.Ordinal);
        long? lastVideoNumber = null;
        long? lastAudioNumber = null;
        var skipped = 0;
        long bytes = 0;
        long audioBytes = 0;
        var segments = 0;
        var stop = "user_stop";
        var cancelled = false;
        string? videoRepId = null;
        string? audioRepId = null;
        var audioSelected = false;

        FileStream? videoOut = null;
        FileStream? audioOut = null;
        try
        {
        try
        {
            videoOut = new FileStream(targetPath, FileMode.Create, FileAccess.Write, FileShare.Read);
            while (!ct.IsCancellationRequested)
            {
                if (DateTimeOffset.UtcNow >= deadline) { stop = "max_duration"; break; }

                string text;
                try
                {
                    text = await FetchTextAsync(manifestUri, ct).ConfigureAwait(false);
                }
                catch (OperationCanceledException) when (ct.IsCancellationRequested)
                {
                    cancelled = true;
                    break;
                }
                catch
                {
                    // A per-request timeout is transient, not a user stop; the
                    // linked timeout token fires without cancelling the caller's
                    // token. Keep the recording alive and retry the manifest.
                    await DelayAsync(refreshInterval, ct).ConfigureAwait(false);
                    if (ct.IsCancellationRequested) { cancelled = true; break; }
                    continue;
                }

                DashManifest manifest;
                try
                {
                    manifest = DashManifestParser.Parse(text, manifestUri, allowDynamic: true);
                }
                catch (DashDrmException) { throw; }
                catch
                {
                    await DelayAsync(refreshInterval, ct).ConfigureAwait(false);
                    if (ct.IsCancellationRequested) { cancelled = true; break; }
                    continue;
                }

                // A live MPD that turned static has ended; keep what is written.
                if (!manifest.IsDynamic)
                {
                    stop = "manifest_static";
                    break;
                }

                var video = FindVideo(manifest, videoRepId);
                if (video is null)
                {
                    if (videoRepId is null)
                    {
                        video = SelectVideo(manifest, videoId);
                        videoRepId = video.Id;
                        if (video.InitializationUri is null)
                            throw new InvalidOperationException(
                                "live DASH video track has no initialization segment");
                        var initPart = Path.Combine(work, "video-init");
                        try
                        {
                            await DownloadPartAsync(new DashSegment(video.InitializationUri, null, null),
                                initPart, ct).ConfigureAwait(false);
                            bytes += await AppendAsync(videoOut, initPart, ct).ConfigureAwait(false);
                        }
                        catch (OperationCanceledException) when (ct.IsCancellationRequested)
                        {
                            cancelled = true;
                            break;
                        }
                        catch (OperationCanceledException)
                        {
                            // The linked request timeout fired, not the caller;
                            // this is a transient init failure, not a user stop.
                            stop = "init_timeout";
                            break;
                        }
                        finally { StreamWorkStore.DeleteFile(initPart); }
                    }
                    else
                    {
                        // The chosen rendition vanished from this window; wait
                        // for it to come back rather than switching tracks.
                        await DelayAsync(refreshInterval, ct).ConfigureAwait(false);
                        if (ct.IsCancellationRequested) { cancelled = true; break; }
                        continue;
                    }
                }

                foreach (var segment in video.Segments)
                {
                    var key = SegmentKey(segment);
                    if (lastVideoNumber is { } last && segment.Number is { } number && number <= last) continue;
                    if (!seenVideo.Add(key)) continue;
                    var part = Path.Combine(work, "v-" + seenVideo.Count.ToString("D10"));
                    try
                    {
                        await DownloadPartAsync(segment, part, ct).ConfigureAwait(false);
                        bytes += await AppendAsync(videoOut, part, ct).ConfigureAwait(false);
                        if (segment.Number is { } appendedNumber) lastVideoNumber = appendedNumber;
                        segments++;
                        progress?.Invoke(bytes, 0);
                    }
                    catch (OperationCanceledException) when (ct.IsCancellationRequested) { cancelled = true; }
                    catch (OperationCanceledException) { skipped++; /* per-request timeout */ }
                    catch { skipped++; /* left the live window before it could be fetched */ }
                    finally { StreamWorkStore.DeleteFile(part); }
                    if (cancelled) break;
                }
                if (cancelled) break;

                // Audio: the default (or explicitly requested) rendition is
                // frozen when it first appears; later windows are matched by id.
                if (!audioSelected)
                {
                    var audio = SelectAudio(manifest, audioId);
                    if (audio is not null)
                    {
                        audioRepId = audio.Id;
                        audioSelected = true;
                    }
                }
                if (audioSelected)
                {
                    var audio = manifest.Audios.FirstOrDefault(a =>
                        string.Equals(a.Id, audioRepId, StringComparison.Ordinal));
                    if (audio is not null)
                    {
                        audioOut ??= new FileStream(audioPath, FileMode.Create, FileAccess.Write, FileShare.Read);
                        if (audioOut.Length == 0 && audio.InitializationUri is { } audioInit)
                        {
                            var initPart = Path.Combine(work, "audio-init");
                            try
                            {
                                await DownloadPartAsync(new DashSegment(audioInit, null, null),
                                    initPart, ct).ConfigureAwait(false);
                                var written = await AppendAsync(audioOut, initPart, ct).ConfigureAwait(false);
                                audioBytes += written;
                                bytes += written;
                            }
                            catch (OperationCanceledException) when (ct.IsCancellationRequested)
                            {
                                cancelled = true;
                                break;
                            }
                            catch (OperationCanceledException)
                            {
                                stop = "init_timeout";
                                break;
                            }
                            finally { StreamWorkStore.DeleteFile(initPart); }
                        }
                        foreach (var segment in audio.Segments)
                        {
                            var key = SegmentKey(segment);
                            if (lastAudioNumber is { } last && segment.Number is { } number && number <= last) continue;
                            if (!seenAudio.Add(key)) continue;
                            var part = Path.Combine(work, "a-" + seenAudio.Count.ToString("D10"));
                            try
                            {
                                await DownloadPartAsync(segment, part, ct).ConfigureAwait(false);
                                var written = await AppendAsync(audioOut, part, ct).ConfigureAwait(false);
                                audioBytes += written;
                                bytes += written;
                                if (segment.Number is { } appendedNumber) lastAudioNumber = appendedNumber;
                                progress?.Invoke(bytes, 0);
                            }
                            catch (OperationCanceledException) when (ct.IsCancellationRequested) { cancelled = true; }
                            catch (OperationCanceledException) { skipped++; /* per-request timeout */ }
                            catch { skipped++; }
                            finally { StreamWorkStore.DeleteFile(part); }
                            if (cancelled) break;
                        }
                    }
                }
                if (cancelled) break;

                await DelayAsync(refreshInterval, ct).ConfigureAwait(false);
                if (ct.IsCancellationRequested) { cancelled = true; break; }
            }

            try { await videoOut.FlushAsync(CancellationToken.None).ConfigureAwait(false); } catch { }
            if (audioOut is not null)
                try { await audioOut.FlushAsync(CancellationToken.None).ConfigureAwait(false); } catch { }
        }
        finally
        {
            try { videoOut?.Dispose(); } catch { }
            try { audioOut?.Dispose(); } catch { }
        }

        if (cancelled || ct.IsCancellationRequested) stop = "user_stop";

        var note = "";
        if (audioBytes > 0 && File.Exists(audioPath))
        {
            // Existing muxer, invoked once, after both tracks are complete.
            var muxed = targetPath + ".mux.mp4";
            try
            {
                await Task.Run(() => DashMuxer.Mux(targetPath, audioPath, muxed), CancellationToken.None)
                    .ConfigureAwait(false);
                if (File.Exists(muxed) && new FileInfo(muxed).Length > 0)
                {
                    File.Move(muxed, targetPath, overwrite: true);
                }
                else
                {
                    note = "audio track could not be muxed; video track kept";
                }
            }
            catch
            {
                note = "audio track could not be muxed; video track kept";
            }
            finally
            {
                try { if (File.Exists(muxed)) File.Delete(muxed); } catch { }
            }
        }
        else
        {
            note = "video-only: no audio representation was recorded";
        }
        if (skipped > 0)
            note = (note.Length > 0 ? note + "; " : "") + skipped + " segment(s) left the window before they could be fetched";

        var finalBytes = File.Exists(targetPath) ? new FileInfo(targetPath).Length : bytes;
        return new LiveRecordingResult(finalBytes, segments, stop, DateTimeOffset.UtcNow - started,
            targetPath, "dash", note);
        }
        finally
        {
            try { Directory.Delete(work, true); } catch { }
        }
    }

    // The chosen rendition is looked up by id in each refreshed window; a
    // missing or protected rendition is never silently swapped for another.
    private static DashRepresentation? FindVideo(DashManifest manifest, string? chosenId)
        => chosenId is null
            ? null
            : manifest.Videos.FirstOrDefault(v => string.Equals(v.Id, chosenId, StringComparison.Ordinal));

    private static DashRepresentation SelectVideo(DashManifest manifest, string? videoId)
    {
        if (!string.IsNullOrWhiteSpace(videoId))
        {
            var wanted = manifest.Videos.FirstOrDefault(v =>
                string.Equals(v.Id, videoId, StringComparison.Ordinal))
                ?? throw new InvalidOperationException($"DASH video representation '{videoId}' was not found");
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
                string.Equals(a.Id, audioId, StringComparison.Ordinal))
                ?? throw new InvalidOperationException($"DASH audio representation '{audioId}' was not found");
            if (wanted.IsProtected) throw new DashDrmException("DRM-protected DASH audio (not supported)");
            return wanted;
        }
        return manifest.Audios.Where(a => !a.IsProtected)
            .OrderByDescending(a => a.IsMain)
            .ThenByDescending(a => a.Bandwidth)
            .FirstOrDefault();
    }

    private static string SegmentKey(DashSegment segment)
        => segment.Number is { } number
            ? "n:" + number
            : segment.Time is { } time
                ? "t:" + time
                : "u:" + segment.Uri.AbsoluteUri + "#" + segment.RangeStart + "-" + segment.RangeLength;

    private async Task<string> FetchTextAsync(Uri uri, CancellationToken ct)
    {
        using var timeout = CancellationTokenSource.CreateLinkedTokenSource(ct);
        timeout.CancelAfter(TimeSpan.FromSeconds(10));
        using var response = await _http
            .GetAsync(uri, HttpCompletionOption.ResponseHeadersRead, timeout.Token)
            .ConfigureAwait(false);
        response.EnsureSuccessStatusCode();
        var text = await response.Content.ReadAsStringAsync(timeout.Token).ConfigureAwait(false);
        if (text.Length > 4 * 1024 * 1024)
            throw new InvalidOperationException("DASH manifest is too large");
        return text;
    }

    private async Task DownloadPartAsync(DashSegment segment, string path, CancellationToken ct)
    {
        Exception? last = null;
        for (var attempt = 0; attempt < 4; attempt++)
        {
            ct.ThrowIfCancellationRequested();
            try
            {
                using var request = new HttpRequestMessage(HttpMethod.Get, segment.Uri);
                if (segment.RangeStart is { } start && segment.RangeLength is { } length && length > 0)
                {
                    request.Headers.Range = new RangeHeaderValue(start, start + length - 1);
                }
                using var timeout = CancellationTokenSource.CreateLinkedTokenSource(ct);
                timeout.CancelAfter(TimeSpan.FromSeconds(30));
                using var response = await _http
                    .SendAsync(request, HttpCompletionOption.ResponseHeadersRead, timeout.Token)
                    .ConfigureAwait(false);
                if (!response.IsSuccessStatusCode)
                {
                    throw new HttpRequestException(
                        $"DASH segment request failed with {(int)response.StatusCode}");
                }
                await using var source = await response.Content.ReadAsStreamAsync(timeout.Token)
                    .ConfigureAwait(false);
                await using (var output = new FileStream(path, FileMode.Create, FileAccess.Write, FileShare.None))
                {
                    await source.CopyToAsync(output, timeout.Token).ConfigureAwait(false);
                }
                return;
            }
            catch (OperationCanceledException) when (!ct.IsCancellationRequested)
            {
                last = new TimeoutException("DASH segment request timed out");
            }
            catch (OperationCanceledException) { throw; }
            catch (Exception ex)
            {
                last = ex;
                StreamWorkStore.DeleteFile(path);
            }
            await Task.Delay(250 * (attempt + 1), ct).ConfigureAwait(false);
        }
        throw last ?? new IOException("DASH segment download failed");
    }

    private static async Task<long> AppendAsync(FileStream output, string path, CancellationToken ct)
    {
        await using var input = File.OpenRead(path);
        await input.CopyToAsync(output, ct).ConfigureAwait(false);
        await output.FlushAsync(ct).ConfigureAwait(false);
        return input.Length;
    }

    private static async Task DelayAsync(TimeSpan delay, CancellationToken ct)
    {
        try { await Task.Delay(delay, ct).ConfigureAwait(false); }
        catch (OperationCanceledException) { }
    }
}
