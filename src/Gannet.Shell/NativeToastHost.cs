using System;
using System.IO;
using Gannet.Core.Journal;
using Gannet.Core.NativeToast;

namespace Gannet.Shell;

// TASK 0.99 (F29 / AD-F29-04) — production composition root for opt-in native
// toasts. The WinRT adapter is created ONLY when the setting is ON, the process
// is not elevated, and the OS is supported. With the default OFF config, zero
// registry/HKCU/AUMID side effects occur and the in-app ShowToast path is intact.
public sealed class NativeToastHost : IDisposable
{
    private readonly string _storePath;
    private readonly TorrentJournal _journal;
    private readonly NativeToastStore _store;
    private NativeToastService _service;
    private WinRtToastService? _adapter;
    private bool _disposed;

    public NativeToastHost(string profileRoot, TorrentJournal journal)
    {
        _journal = journal;
        _storePath = Path.Combine(profileRoot, "native-toast-config.json");
        _store = new NativeToastStore(_storePath, journal);
        _service = new NativeToastService(_store.Load(), journal,
            isElevated: () => WinRtToastService.IsElevated,
            isSupportedOs: () => WinRtToastService.IsSupportedOs);
        if (_service.ShouldRegister()) EnsureAdapter();
    }

    public NativeToastConfig Config => _service.Config;
    public NativeToastService Service => _service;
    public bool NativeActive => _adapter?.IsRegistered ?? false;
    public string StorePath => _storePath;

    private void EnsureAdapter()
    {
        if (_adapter is not null) return;
        _adapter = new WinRtToastService();
        _adapter.Activated += OnAdapterActivated;
        var ok = _adapter.Register();
        _service.RecordRegistration(ok);
        if (!ok) { _adapter.Dispose(); _adapter = null; }
    }

    private void OnAdapterActivated(object? sender, string args)
    {
        var a = NativeToastFacts.ParseActivation(args, _adapter?.KnownDownloadIds ?? new System.Collections.Generic.HashSet<string>(), DateTimeOffset.UtcNow);
        _service.RecordActivation(a);
        ActivationRequested?.Invoke(this, a);
    }

    public event EventHandler<NativeToastActivation>? ActivationRequested;

    public bool TrySave(NativeToastConfig config)
    {
        if (_disposed || config == _service.Config) return false;
        if (!_store.TrySave(config)) return false;
        _service.ApplyConfig(config);
        if (_service.ShouldRegister()) EnsureAdapter();
        else TearDownAdapter();
        return true;
    }

    // Called from the existing CompletionOutbox delivery path. In-app ShowToast
    // remains the primary path (AD-F29-02: native is ALONGSIDE, never instead).
    public bool EmitForCompletion(NativeToastRequest request)
    {
        if (_disposed || !_service.ShouldRegister()) return false;
        EnsureAdapter();
        if (_adapter is null) return false;
        var group = NativeToastFacts.BuildGroup(_service.Config);
        var ok = _adapter.Show(request, group);
        _service.Deliver(request, ok, ok ? null : NativeToastFacts.ReasonRegistrationFailed);
        return ok;
    }

    public void RecordFallback(NativeToastRequest request, string reason)
        => _service.Deliver(request, false, reason);

    public IReadOnlyList<string> ReadbackTags()
        => _adapter?.ReadbackTags() ?? Array.Empty<string>();

    public bool AumidExists() => _adapter?.AumidExistsInRegistry() ?? false;

    public void TeardownForTest()
    {
        TearDownAdapter();
        _service.RecordTeardown();
    }

    private void TearDownAdapter()
    {
        if (_adapter is null) return;
        _adapter.Activated -= OnAdapterActivated;
        _adapter.Dispose();
        _adapter = null;
    }

    public void Dispose()
    {
        if (_disposed) return;
        TearDownAdapter();
        _service.Dispose();
        ActivationRequested = null;
        _disposed = true;
    }
}
