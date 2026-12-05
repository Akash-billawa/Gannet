using System;
using System.Collections.Generic;
using Gannet.Core.Journal;

namespace Gannet.Core.VariantPicker;

// A pre-download picker request published for the shipped UI host.
public sealed record PickerRequest(
    string DownloadId,
    VariantEnumeration Enumeration,
    bool AutoEagerStartBlocked,
    DateTimeOffset AtUtc);

// TASK 0.91 (F13, §4): UI integration, NOT actuation. No C1, no Gate, no
// engine write, no pipeline mutation, no polling loop. Selection is
// user-initiated only and pre-download (AD-91-01/05/06).
public sealed class PickerService : IDisposable
{
    private readonly Func<DateTimeOffset> _clock;
    private readonly TorrentJournal? _journal;
    private PickerConfig _config;
    private bool _disposed;
    private readonly Dictionary<string, VariantSelection> _selections =
        new(StringComparer.OrdinalIgnoreCase);

    public PickerService(
        PickerConfig config,
        Func<DateTimeOffset>? clock = null,
        TorrentJournal? journal = null)
    {
        _config = config;
        _clock = clock ?? (() => DateTimeOffset.UtcNow);
        _journal = journal;
    }

    public PickerConfig Config => _config;
    public int RequestCount { get; private set; }
    public int SelectionCount { get; private set; }
    public int JournalEmissionCount { get; private set; }
    public VariantSelection? LastSelection { get; private set; }
    public VariantEnumeration? LastEnumeration { get; private set; }

    public event EventHandler<PickerRequest>? PickerRequested;
    public event EventHandler<VariantSelection>? SelectionPublished;

    public bool IsUserInitiated(string source)
        => !string.IsNullOrWhiteSpace(source)
            && !source.Equals("system", StringComparison.OrdinalIgnoreCase)
            && !source.Equals("auto", StringComparison.OrdinalIgnoreCase);

    public VariantSelection? SelectionFor(string downloadId)
        => _selections.TryGetValue(downloadId, out var s) ? s : null;

    // AD-91-05: invoked before AddDownloadAsync. Eager start is blocked until
    // selection (or default/no-interaction) is recorded.
    public PickerRequest? OnDownloadStart(string downloadId, VariantEnumeration enumeration, DateTimeOffset? now = null)
    {
        if (_disposed || !_config.MasterEnabled || !_config.IsValid || !_config.ShowPickerOnDownload) return null;
        var ts = now ?? _clock();
        RequestCount++;
        LastEnumeration = enumeration;
        Journal("picker.shown", downloadId, new
        {
            kind = enumeration.Kind.ToString(), audio_count = enumeration.Audio.Count,
            subtitle_count = enumeration.Subtitles.Count, parse_succeeded = enumeration.ParseSucceeded,
            eager_start_blocked = true
        });
        var request = new PickerRequest(downloadId, enumeration, true, ts);
        PickerRequested?.Invoke(this, request);
        return request;
    }

    // User-initiated selection only. Source must be a real affordance.
    public VariantSelection RecordSelection(
        string downloadId, string? audioId, string? textId, string source,
        DateTimeOffset? now = null, string? videoId = null)
    {
        var ts = now ?? _clock();
        if (_disposed || !IsUserInitiated(source) || !_config.MasterEnabled)
            return new VariantSelection(downloadId, audioId, textId, "rejected", ts) { VideoId = videoId };
        if (videoId is not null && LastEnumeration is not null
            && !LastEnumeration.Videos.Any(v => v.Id == videoId))
            return new VariantSelection(downloadId, audioId, textId, "unavailable-track", ts) { VideoId = videoId };
        if (audioId is not null && LastEnumeration is not null
            && !LastEnumeration.Audio.Any(a => a.Id == audioId))
            return new VariantSelection(downloadId, audioId, textId, "unavailable-track", ts) { VideoId = videoId };
        if (textId is not null && LastEnumeration is not null
            && !LastEnumeration.Subtitles.Any(t => t.Id == textId))
            return new VariantSelection(downloadId, audioId, textId, "unavailable-track", ts) { VideoId = videoId };

        var selection = new VariantSelection(downloadId, audioId, textId, source, ts) { VideoId = videoId };
        // Change-only: a duplicate selection is a no-op (no journal flood).
        if (_selections.TryGetValue(downloadId, out var prior)
            && prior.AudioId == selection.AudioId && prior.TextId == selection.TextId
            && prior.VideoId == selection.VideoId && prior.Source == selection.Source)
            return prior;
        _selections[downloadId] = selection;
        LastSelection = selection;
        SelectionCount++;
        Journal("picker.variant_selected", downloadId, new
        {
            video_id = videoId, audio_id = audioId, text_id = textId, selection_source = source
        });
        SelectionPublished?.Invoke(this, selection);
        return selection;
    }

    // No user interaction: existing default behavior applies (AD-91-05).
    public VariantSelection RecordNoInteraction(string downloadId, DateTimeOffset? now = null)
    {
        var ts = now ?? _clock();
        var selection = new VariantSelection(downloadId, null, null, "default", ts);
        _selections[downloadId] = selection;
        LastSelection = selection;
        Journal("picker.flag_changed", downloadId, new { flag = "default_behavior", reason = "no-interaction" });
        return selection;
    }

    public void ApplyConfigNow(PickerConfig config)
    {
        if (_disposed || config == _config) return;
        _config = config;
        Journal("picker.config_changed", "picker:all", new { event_kind = "config_set", valid = config.IsValid });
    }

    public const int ConfigDebounceMs = 250;
    private PickerConfig? _pendingConfig;
    private DateTimeOffset _pendingAt;

    public void SetConfig(PickerConfig config, DateTimeOffset? now = null)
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
        Journal("picker.config_changed", "picker:all", new { event_kind = "config_set", valid = settled.IsValid });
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
        LastSelection = null;
        LastEnumeration = null;
        PickerRequested = null;
        SelectionPublished = null;
    }
}
