using System;
using System.Collections.Generic;
using Gannet.Core.Journal;

namespace Gannet.Core.ToastPreferences;

// TASK 0.97 (F27, §4): additive UI integration, NOT actuation. Gates the
// shipped in-app ShowToast per event type; hooks the existing completion
// dispatcher (no new loop); no native OS toast (RES-97-02), no post-close
// delivery (OQ7), no fabricated state (AD-97-01).
public sealed class ToastPreferencesService : IDisposable
{
    private readonly Func<DateTimeOffset> _clock;
    private readonly TorrentJournal? _journal;
    private ToastNotificationConfig _config;
    private bool _disposed;
    private readonly Dictionary<string, ToastDeliveryRecord> _records =
        new(StringComparer.OrdinalIgnoreCase);

    public ToastPreferencesService(
        ToastNotificationConfig config,
        Func<DateTimeOffset>? clock = null,
        TorrentJournal? journal = null)
    {
        _config = config;
        _clock = clock ?? (() => DateTimeOffset.UtcNow);
        _journal = journal;
    }

    public ToastNotificationConfig Config => _config;
    public int ToggleCount { get; private set; }
    public int ProcessedCount { get; private set; }
    public int DeliveredCount { get; private set; }
    public int SuppressedCount { get; private set; }
    public int JournalEmissionCount { get; private set; }
    public ToastPreferenceRequest? LastToggle { get; private set; }
    public ToastDeliveryRecord? LastDelivery { get; private set; }

    public event EventHandler<ToastPreferenceRequest>? ToggleRequested;
    public event EventHandler<ToastDeliveryRecord>? DeliveryPublished;

    public bool IsUserInitiated(string source)
        => !string.IsNullOrWhiteSpace(source)
            && !source.Equals("system", StringComparison.OrdinalIgnoreCase)
            && !source.Equals("auto", StringComparison.OrdinalIgnoreCase);

    public bool ShouldDeliver(ToastEventType type)
        => !_disposed && _config.MasterEnabled && _config.IsValid
            && ToastFacts.EnabledFor(_config, type);

    // User-initiated per-event-type toggle only; no automatic display mutation.
    public ToastPreferenceRequest? RequestToggle(
        string requestId, ToastEventType type, bool visible, string source, DateTimeOffset? now = null)
    {
        if (_disposed || !_config.MasterEnabled || !_config.IsValid || !IsUserInitiated(source)) return null;
        var ts = now ?? _clock();
        ToggleCount++;
        var request = new ToastPreferenceRequest(requestId, type, visible, source, ts);
        LastToggle = request;
        Journal("toast.display_toggled", requestId, new
        {
            event_type = type.ToString(), visible, source,
            new_notification_framework = false, no_rebind = true
        });
        ApplyToggle(type, visible);
        ToggleRequested?.Invoke(this, request);
        return request;
    }

    private void ApplyToggle(ToastEventType type, bool visible)
    {
        _config = type switch
        {
            ToastEventType.Completion => _config with { ShowCompletionToast = visible },
            ToastEventType.Error => _config with { ShowErrorToast = visible },
            ToastEventType.Warning => _config with { ShowWarningToast = visible },
            _ => _config
        };
    }

    // Called when the shipped completion dispatcher delivers a real event.
    // No fabricated toasts; delivered flag comes from the preference gate.
    public ToastDeliveryRecord ProcessEvent(
        string eventId, ToastEventType type, DateTimeOffset? now = null)
    {
        var ts = now ?? _clock();
        ProcessedCount++;
        var deliver = ShouldDeliver(type);
        var reason = !_config.MasterEnabled ? ToastFacts.ReasonMasterOff
            : deliver ? ToastFacts.ReasonEnabled : ToastFacts.ReasonDisabled;
        if (deliver) DeliveredCount++; else SuppressedCount++;
        var record = new ToastDeliveryRecord(eventId, type, deliver, reason, ts);
        _records[eventId] = record;
        LastDelivery = record;
        Journal(deliver ? "toast.delivered" : "toast.event_processed", eventId, new
        {
            event_type = type.ToString(), delivered = deliver, reason,
            framework = "in_app_ShowToast", os_api = false
        });
        DeliveryPublished?.Invoke(this, record);
        return record;
    }

    public ToastDeliveryRecord RecordNoDelivery(string eventId, DateTimeOffset? now = null)
    {
        var ts = now ?? _clock();
        var record = new ToastDeliveryRecord(eventId, ToastEventType.Completion,
            false, ToastFacts.ReasonNoDelivery, ts);
        _records[eventId] = record;
        LastDelivery = record;
        Journal("toast.flag_changed", eventId, new
        { flag = "no_delivery", reason = "no-event" });
        return record;
    }

    public void ApplyConfigNow(ToastNotificationConfig config)
    {
        if (_disposed || config == _config) return;
        _config = config;
        Journal("toast.config_changed", "toast:all", new
        { event_kind = "config_set", valid = config.IsValid });
    }

    public const int ConfigDebounceMs = 250;
    private ToastNotificationConfig? _pendingConfig;
    private DateTimeOffset _pendingAt;

    public void SetConfig(ToastNotificationConfig config, DateTimeOffset? now = null)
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
        Journal("toast.config_changed", "toast:all", new
        { event_kind = "config_set", valid = settled.IsValid });
        return true;
    }

    private void Journal(string kind, string eventId, object evidence)
    {
        _journal?.Append(JournalEvent.Create(kind, torrentId: eventId, actor: "user", evidence: evidence));
        JournalEmissionCount++;
    }

    public void Dispose()
    {
        if (_disposed) return;
        _disposed = true;
        _records.Clear();
        LastToggle = null;
        LastDelivery = null;
        ToggleRequested = null;
        DeliveryPublished = null;
    }
}
