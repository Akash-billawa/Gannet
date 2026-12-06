using System;
using System.Collections.Generic;
using Gannet.Core.Journal;

namespace Gannet.Core.NativeToast;

// Pure decision layer: decides whether a native toast is attempted, records the
// outcome, and never touches WinRT/HKCU. The Shell adapter does the OS work.
public sealed class NativeToastService : IDisposable
{
    private readonly TorrentJournal? _journal;
    private readonly Func<bool> _isElevated;
    private readonly Func<bool> _isSupportedOs;
    private NativeToastConfig _config;
    private bool _disposed;
    private int _registrations;
    private int _attempts;
    private int _emitted;
    private readonly List<NativeToastDelivery> _deliveries = new();

    public NativeToastService(
        NativeToastConfig config,
        TorrentJournal? journal = null,
        Func<bool>? isElevated = null,
        Func<bool>? isSupportedOs = null)
    {
        _config = config;
        _journal = journal;
        _isElevated = isElevated ?? (() => false);
        _isSupportedOs = isSupportedOs ?? (() => true);
    }

    public NativeToastConfig Config => _config;
    public int RegistrationCount => _registrations;
    public int NativeAttemptCount => _attempts;
    public int NativeEmitCount => _emitted;
    public IReadOnlyList<NativeToastDelivery> Deliveries => _deliveries;
    public bool IsEnabled => _config.EnableNativeWindowsToasts && _config.IsValid;

    public bool ShouldRegister()
        => IsEnabled && !_isElevated() && _isSupportedOs();

    public string DegradeReason()
    {
        if (!_config.EnableNativeWindowsToasts) return NativeToastFacts.ReasonOff;
        if (!_config.IsValid) return "invalid_config";
        if (_isElevated()) return NativeToastFacts.ReasonElevated;
        if (!_isSupportedOs()) return NativeToastFacts.ReasonUnsupported;
        return "";
    }

    public void RecordRegistration(bool success)
    {
        if (_disposed) return;
        _registrations++;
        _journal?.Append(JournalEvent.Create("native_toast.registration_changed",
            evidence: new { registered = success, enabled = IsEnabled }));
    }

    public NativeToastDelivery Deliver(NativeToastRequest request, bool nativeEmitted, string? reason = null, DateTimeOffset? now = null)
    {
        var ts = now ?? DateTimeOffset.UtcNow;
        if (_disposed)
            return new NativeToastDelivery(request.EventId, false, false, "disposed", ts);
        var r = reason ?? (nativeEmitted ? NativeToastFacts.ReasonEmitted : DegradeReason());
        _attempts++;
        if (nativeEmitted) _emitted++;
        var d = new NativeToastDelivery(request.EventId, true, nativeEmitted, r, ts);
        _deliveries.Add(d);
        _journal?.Append(JournalEvent.Create(nativeEmitted ? "native_toast.emitted" : "native_toast.degraded",
            evidence: new { event_id = request.EventId, emitted = nativeEmitted, reason = r,
                            tag = NativeToastFacts.BuildTag(request), group = NativeToastFacts.BuildGroup(_config) }));
        return d;
    }

    public void RecordActivation(NativeToastActivation a)
        => _journal?.Append(JournalEvent.Create("native_toast.activation",
            evidence: new { action = a.Action, download_id = a.DownloadId, valid = a.Valid, reason = a.Reason }));

    public void RecordTeardown()
        => _journal?.Append(JournalEvent.Create("native_toast.teardown",
            evidence: new { group = NativeToastFacts.BuildGroup(_config), registrations = _registrations }));

    public void ApplyConfig(NativeToastConfig config)
    {
        if (_disposed || config == _config) return;
        _config = config;
        _journal?.Append(JournalEvent.Create("native_toast.config_changed",
            evidence: new { enabled = config.EnableNativeWindowsToasts }));
    }

    public void Dispose()
    {
        if (_disposed) return;
        _disposed = true;
        _deliveries.Clear();
    }
}
