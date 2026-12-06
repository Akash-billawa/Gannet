using System;
using System.IO;
using Gannet.Core.Journal;
using Gannet.Core.ToastPreferences;

namespace Gannet.Shell;

// TASK 0.97 (F27 / PANEL-TOAST): the SHIPPED app composition root for the
// ADDITIVE in-app toast preference layer. UI integration ONLY — it gates the
// existing MainWindow.ShowToast (MainWindow.xaml.cs:6299-6311) and hooks the
// PRE-EXISTING CompletionActionDispatcher deliver edge. No native OS toast API,
// no notification framework, no new rendering path, no second polling loop, no
// C1/Gate contribution, no rebind of existing AutomationIds (AT-13).
//
// Mirror of the 0.95/0.96 host pattern (ToolbarResponsiveHost / SpeedGraphHost).
// The Core service is the only producer of truth; this host is a pure pass-through
// that persists the display config through the versioned atomic ToastStore.
public sealed class ToastPreferencesHost : IDisposable
{
    private readonly ToastStore _store;
    private readonly ToastPreferencesService _service;
    private bool _disposed;

    // Static UI-side request edge. The ToastPreferencesPanel publishes a
    // USER-INITIATED per-event visibility request through host.RequestToggle;
    // the Core service raises ToggleRequested, which this host bridges here.
    // MainWindow consumes it and only updates its own panel status text — no
    // second toggle implementation, no fabricated display state.
    public static Action<Gannet.Core.ToastPreferences.ToastPreferenceRequest>? ToggleRequested;

    public ToastPreferencesHost(string profileRoot, TorrentJournal journal)
    {
        _store = new ToastStore(Path.Combine(profileRoot, "toast-preferences.json"), journal);
        _service = new ToastPreferencesService(_store.Load(),
            clock: () => DateTimeOffset.UtcNow, journal: journal);
        _service.ToggleRequested += (_, request) => ToggleRequested?.Invoke(request);
    }

    public ToastPreferencesService Service => _service;
    public ToastNotificationConfig Config => _service.Config;
    public ToastStore Store => _store;

    // Gate called from the shipped ShowToast call sites BEFORE the existing
    // in-app toast is invoked. No new rendering: when false, the caller simply
    // skips the existing ShowToast(...) call.
    public bool ShouldDeliver(ToastEventType type) => !_disposed && _service.ShouldDeliver(type);

    // Real completion/outbox event delivered by the shipped dispatcher hook.
    // Records delivered/suppressed counts and journal evidence; never fabricates
    // a toast and never queues anything for after Gannet closes (OQ7).
    public ToastDeliveryRecord? ProcessEvent(string eventId, ToastEventType type)
        => _disposed ? null : _service.ProcessEvent(eventId, type, DateTimeOffset.UtcNow);

    // User-initiated per-event visibility only. Persists the resulting config
    // through the shipped versioned atomic store; returns null for master-off /
    // invalid config / non-user source (no automatic display mutation).
    public ToastPreferenceRequest? RequestToggle(ToastEventType type, bool visible, string source)
    {
        if (_disposed) return null;
        var request = _service.RequestToggle(
            "toast:toggle-" + Guid.NewGuid().ToString("N"), type, visible, source, DateTimeOffset.UtcNow);
        if (request is not null) _store.TrySave(_service.Config);
        return request;
    }

    // Master on/off (not a per-event toggle). Applies immediately and persists.
    public void ApplyConfigNow(ToastNotificationConfig config)
    {
        if (_disposed) return;
        _service.ApplyConfigNow(config);
        _store.TrySave(_service.Config);
    }

    public void Dispose()
    {
        if (_disposed) return;
        _disposed = true;
        ToggleRequested = null;
        _service.Dispose();
    }
}
