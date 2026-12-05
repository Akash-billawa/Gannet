using System;
using System.IO;
using Gannet.Core.Journal;
using Gannet.Core.ToolbarResponsive;

namespace Gannet.Shell;

// TASK 0.95 (F17 / PANEL-TOOLBAR): the SHIPPED app composition root for the
// ADDITIVE responsive-toolbar UI integration. UI integration ONLY — no new
// layout engine, no MainWindow.xaml structural rewrite, no new theme engine, no
// polling loop, no C1/Gate/hold (AD-95-01). The size-based density adaptation
// is ALREADY SHIPPED (MainWindow SizeChanged -> UpdateHeaderResponsiveLayout ->
// ToolbarDensityTier -> ApplyToolbar); this host only records WPF events and
// user density intent and journals them. The shipped MainWindow path drives the
// real layout. Mirrors the shipped 0.92/0.93/0.94 host pattern.
public sealed class ToolbarResponsiveHost : IDisposable
{
    private readonly ToolbarStore _store;
    private readonly ToolbarResponsiveService _service;
    private bool _disposed;

    // Static UI-side request edge. The ToolbarResponsivePanel publishes a
    // USER-INITIATED density request here; MainWindow consumes it and drives the
    // EXISTING OnToggleCompactDensity state path (CompactDensityMenuItem +
    // CompactRowDensity) — no second toggle implementation. Declared as a
    // delegate field (not a C# event) so UI code can publish, mirroring
    // DvrHost.DvrCaptureRequested / GrabberUiHost.GrabberCrawlRequested exactly.
    public static Action<ToolbarDensityRequest>? DensityChangeRequested;

    public ToolbarResponsiveHost(string profileRoot, TorrentJournal journal)
    {
        _store = new ToolbarStore(Path.Combine(profileRoot, "toolbar-responsive.json"), journal);
        _service = new ToolbarResponsiveService(_store.Load(),
            clock: () => DateTimeOffset.UtcNow, journal: journal);
    }

    public ToolbarResponsiveService Service => _service;
    public ToolbarResponsiveConfig Config => _service.Config;
    public ToolbarStore Store => _store;

    // Event-driven recording only (no polling). Ids are generated here so the
    // callers pass just the observed width; the journal carries the event kind.
    public ToolbarAdaptationRecord RecordSizeChanged(double width)
        => _service.RecordSizeChanged("toolbar:size-" + Guid.NewGuid().ToString("N"),
            width, DateTimeOffset.UtcNow);

    // AD-95-01: the only new adaptation trigger — a DpiChanged WPF subscription
    // calling the shipped UpdateHeaderResponsiveLayout/ApplyToolbar path.
    public ToolbarAdaptationRecord RecordDpiChanged(double width)
        => _service.RecordDpiChanged("toolbar:dpi-" + Guid.NewGuid().ToString("N"),
            width, DateTimeOffset.UtcNow);

    // User-initiated density only — never inferred from size/DPI (R-95-10/11).
    // Returns null for master-off / invalid config / non-user source.
    public ToolbarDensityRequest? RequestDensity(ToolbarDensityPreference density, string source)
        => _service.RequestDensity("toolbar:density-" + Guid.NewGuid().ToString("N"),
            density, source, DateTimeOffset.UtcNow);

    public void ApplyConfigNow(ToolbarResponsiveConfig config)
    {
        _service.ApplyConfigNow(config);
        _store.TrySave(_service.Config);
    }

    public void Dispose()
    {
        if (_disposed) return;
        _disposed = true;
        DensityChangeRequested = null;
        _service.Dispose();
    }
}
