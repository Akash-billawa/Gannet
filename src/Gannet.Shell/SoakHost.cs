using System;
using System.Collections.Generic;
using System.IO;
using Gannet.Core.Journal;
using Gannet.Core.SoakHarness;

namespace Gannet.Shell;

// TASK 0.98 (F28 / PANEL-SOAK): the SHIPPED app composition root for the FINAL
// bounded system soak. This is a thin, pass-through host over the frozen Core
// SoakStore / SoakService — NO new validation engine, NO new polling loop, NO
// C1/Gate registration, NO engine/torrent/stream write, NO rebind of any
// existing AutomationId (AT-13). All persisted state is confined to the
// disposable profile root supplied by the caller (a --test-mode --test-profile
// run in evidence; the production profile is never targeted by this host).
//
// Mirrors the 0.96/0.97 host pattern (SpeedGraphHost / ToastPreferencesHost):
// own a versioned store, construct the Core service with it, and bridge the
// service's invocation event onto a static UI-side delegate. The SoakPanel
// publishes user intent through this host; MainWindow is the single consumer
// of the static edge.
public sealed class SoakHost : IDisposable
{
    // Static UI-side request edge: the service is the ONLY producer; this host
    // is a pure pass-through. MainWindow subscribes once and drives the shipped
    // validation path. Declared as a delegate field (not a C# event) so UI code
    // can publish, mirroring SpeedGraphHost.DisplayToggleRequested and
    // ToastPreferencesHost.ToggleRequested exactly.
    public static Action<string>? SoakInvocationRequested;

    private readonly SoakStore _store;
    private readonly SoakService _service;
    private bool _disposed;

    public SoakHost(string profileRoot, TorrentJournal journal)
    {
        _store = new SoakStore(Path.Combine(profileRoot, "soak-config.json"), journal);
        _service = new SoakService(_store.Load(),
            clock: () => DateTimeOffset.UtcNow, journal: journal);
        _service.SoakInvocationRequested += (_, runId) => SoakInvocationRequested?.Invoke(runId);
    }

    public SoakService Service => _service;
    public SoakConfig Config => _service.Config;
    public SoakStore Store => _store;

    // User-initiated, bounded start only. The Core service refuses master-off,
    // invalid config, a non-user source, or a non-positive workload.
    public bool StartSoak(string runId, int workloadEvents, string source)
        => !_disposed && _service.StartSoak(runId, workloadEvents, source);

    // Event-driven recording into the real shipped journal. No fetch loop and
    // no fabricated engine/stream/torrent state — the caller supplies the event
    // identity/kind; the service records and journals it.
    public SoakEventRecord ProcessEvent(string eventId, string kind)
        => _service.ProcessEvent(eventId, kind);

    public SoakCompletion? Complete(string runId, string reason)
        => _disposed ? null : _service.Complete(runId, reason);

    // v1.1 / AD-98-01: shipped-app completion path — per-RES dispositions and
    // reasons derived from each obligation's own named feature segment.
    public SoakCompletion? CompleteWithSegments(
        string runId, string reason, IReadOnlyDictionary<string, SoakSegmentResult> segments)
        => _disposed ? null : _service.CompleteWithSegments(runId, reason, segments);

    public ResMatrixRow SetDisposition(string resId, ResDisposition disposition, string reason)
        => _service.SetDisposition(resId, disposition, reason);

    public IReadOnlyList<ResMatrixRow> MatrixSnapshot() => _service.MatrixSnapshot();

    // Immediate config apply + atomic versioned persistence through the SHIPPED
    // store only (no second persistence path).
    public void ApplyConfigNow(SoakConfig config)
    {
        if (_disposed) return;
        _service.ApplyConfigNow(config);
        _store.TrySave(_service.Config);
    }

    public void Dispose()
    {
        if (_disposed) return;
        _disposed = true;
        SoakInvocationRequested = null;
        _service.Dispose();
    }
}
