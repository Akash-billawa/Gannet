using System;
using System.Collections.Generic;
using System.Linq;
using Gannet.Core.Journal;

namespace Gannet.Core.AudioExtract;

// TASK 0.92 (F14, §4): UI integration, NOT actuation. No C1, no Gate, no new
// muxer/probe, no new download path, no polling loop. The quick action records
// user intent + format attribution and publishes a request; the shipped host
// drives the existing AddDownloadAsync audio-only path (AD-92-02/03).
public sealed class AudioExtractService : IDisposable
{
    private readonly Func<DateTimeOffset> _clock;
    private readonly TorrentJournal? _journal;
    private readonly Func<bool> _ffmpegAvailable;
    private AudioExtractConfig _config;
    private bool _disposed;
    private readonly Dictionary<string, AudioExtractSelection> _selections =
        new(StringComparer.OrdinalIgnoreCase);

    public AudioExtractService(
        AudioExtractConfig config,
        Func<DateTimeOffset>? clock = null,
        TorrentJournal? journal = null,
        Func<bool>? ffmpegAvailable = null)
    {
        _config = config;
        _clock = clock ?? (() => DateTimeOffset.UtcNow);
        _journal = journal;
        _ffmpegAvailable = ffmpegAvailable ?? (() => Engine.DashMuxer.CanExtractAudio());
    }

    public AudioExtractConfig Config => _config;
    public int InvocationCount { get; private set; }
    public int SelectionCount { get; private set; }
    public int JournalEmissionCount { get; private set; }
    public AudioExtractRequest? LastRequest { get; private set; }
    public AudioExtractSelection? LastSelection { get; private set; }

    public event EventHandler<AudioExtractRequest>? AudioExtractRequested;
    public event EventHandler<AudioExtractSelection>? SelectionPublished;

    public bool IsUserInitiated(string source)
        => !string.IsNullOrWhiteSpace(source)
            && !source.Equals("system", StringComparison.OrdinalIgnoreCase)
            && !source.Equals("auto", StringComparison.OrdinalIgnoreCase);

    // .m4a is always available (raw audio copy). .mp3 needs bundled ffmpeg via
    // the shipped DashMuxer.ExtractAudio path (AD-92-02).
    public bool IsFormatAvailable(AudioFormat format)
        => format == AudioFormat.M4A || _ffmpegAvailable();

    public IReadOnlyList<AudioFormat> AvailableFormats()
    {
        var list = new List<AudioFormat> { AudioFormat.M4A };
        if (_ffmpegAvailable()) list.Add(AudioFormat.MP3);
        return list;
    }

    public AudioExtractSelection? SelectionFor(string downloadId)
        => _selections.TryGetValue(downloadId, out var s) ? s : null;

    // Pre-download user invocation. Returns null when master off / config
    // invalid / non-user source — no automatic extraction, ever (R-92-12/13).
    public AudioExtractRequest? Invoke(
        string downloadId, string url, AudioFormat format, string source, DateTimeOffset? now = null)
    {
        if (_disposed || !_config.MasterEnabled || !_config.IsValid || !IsUserInitiated(source)) return null;
        if (string.IsNullOrWhiteSpace(url)) return null;
        if (!IsFormatAvailable(format)) return null;
        var ts = now ?? _clock();
        InvocationCount++;
        var request = new AudioExtractRequest(downloadId, url.Trim(), format, source, ts);
        LastRequest = request;
        Journal("audio.extraction_invoked", downloadId, new
        {
            format = format.ToString(),
            target_extension = AudioFacts.ExtensionFor(format),
            invocation_source = source
        });
        AudioExtractRequested?.Invoke(this, request);
        return request;
    }

    // Format selection attribution. Change-only: a duplicate is a no-op, so a
    // rapid re-selection never floods the journal (R-92-14/42).
    public AudioExtractSelection RecordSelection(
        string downloadId, string url, AudioFormat format, string source, DateTimeOffset? now = null)
    {
        var ts = now ?? _clock();
        if (_disposed || !_config.MasterEnabled || !IsUserInitiated(source))
            return Reject(downloadId, url, format, "rejected", ts);
        if (!IsFormatAvailable(format))
            return Reject(downloadId, url, format, "unavailable-format", ts);

        var selection = new AudioExtractSelection(downloadId, url, format,
            AudioFacts.ExtensionFor(format), source, "selected", ts);
        if (_selections.TryGetValue(downloadId, out var prior)
            && prior.Format == selection.Format && prior.Source == selection.Source
            && prior.TargetExtension == selection.TargetExtension)
            return prior;
        _selections[downloadId] = selection;
        LastSelection = selection;
        SelectionCount++;
        Journal("audio.format_selected", downloadId, new
        {
            format = format.ToString(), target_extension = selection.TargetExtension,
            selection_source = source
        });
        SelectionPublished?.Invoke(this, selection);
        return selection;
    }

    // No user interaction: existing default behavior applies (.m4a, no new
    // path). Default behavior is unchanged (R-92-49).
    public AudioExtractSelection RecordDefault(string downloadId, string url, DateTimeOffset? now = null)
    {
        var ts = now ?? _clock();
        var fmt = IsFormatAvailable(_config.DefaultFormat) ? _config.DefaultFormat : AudioFormat.M4A;
        var selection = new AudioExtractSelection(downloadId, url, fmt,
            AudioFacts.ExtensionFor(fmt), "default", "default", ts);
        if (_selections.TryGetValue(downloadId, out var prior) && prior.Status == "default") return prior;
        _selections[downloadId] = selection;
        LastSelection = selection;
        Journal("audio.flag_changed", downloadId, new
        { flag = "default_behavior", reason = "no-interaction" });
        return selection;
    }

    // Reuse assertion: the shipped path already did the conversion; no new
    // converter is involved (R-92-20, DP-10).
    public AudioExtractSelection RecordConversionCompleted(
        string downloadId, string url, AudioFormat format, DateTimeOffset? now = null)
    {
        var ts = now ?? _clock();
        var selection = new AudioExtractSelection(downloadId, url, format,
            AudioFacts.ExtensionFor(format), "shipped-path", "conversion_completed", ts);
        _selections[downloadId] = selection;
        LastSelection = selection;
        Journal("audio.conversion_completed", downloadId, new
        {
            format = format.ToString(), via = "DashMuxer.ExtractAudio", new_converter = false
        });
        return selection;
    }

    // Shipped DRM refusal — never a bypass (R-92-26/28, DP-11).
    public AudioExtractSelection RecordDrmRefused(
        string downloadId, string url, DateTimeOffset? now = null)
    {
        var ts = now ?? _clock();
        var selection = new AudioExtractSelection(downloadId, url, AudioFormat.M4A,
            AudioFacts.M4aExtension, "shipped-path", "drm_refused", ts);
        _selections[downloadId] = selection;
        LastSelection = selection;
        Journal("audio.drm_refused", downloadId, new
        { reason = "DRM-protected stream (not supported)", bypass_attempted = false });
        return selection;
    }

    private AudioExtractSelection Reject(string id, string url, AudioFormat fmt, string status, DateTimeOffset ts)
        => new(id, url, fmt, AudioFacts.ExtensionFor(fmt), "rejected", status, ts);

    public void ApplyConfigNow(AudioExtractConfig config)
    {
        if (_disposed || config == _config) return;
        _config = config;
        Journal("audio.config_changed", "audio:all", new
        { event_kind = "config_set", valid = config.IsValid });
    }

    public const int ConfigDebounceMs = 250;
    private AudioExtractConfig? _pendingConfig;
    private DateTimeOffset _pendingAt;

    public void SetConfig(AudioExtractConfig config, DateTimeOffset? now = null)
    {
        if (_disposed) return;
        _pendingConfig = config;
        _pendingAt = now ?? _clock();
    }

    public bool Settle(DateTimeOffset? now = null)
    {
        if (_disposed || _pendingConfig is null) return false;
        var ts = now ?? _clock();
        if ((ts - _pendingAt).TotalMilliseconds < ConfigDebounceMs) return false;
        var settled = _pendingConfig;
        _pendingConfig = null;
        if (settled == _config) return false;
        _config = settled;
        Journal("audio.config_changed", "audio:all", new
        { event_kind = "config_set", valid = settled.IsValid });
        return true;
    }

    private void Journal(string kind, string downloadId, object evidence)
    {
        _journal?.Append(JournalEvent.Create(kind, torrentId: downloadId, actor: "user", evidence: evidence));
        JournalEmissionCount++;
    }

    public void Dispose()
    {
        if (_disposed) return;
        _disposed = true;
        _selections.Clear();
        LastRequest = null;
        LastSelection = null;
        AudioExtractRequested = null;
        SelectionPublished = null;
    }
}
