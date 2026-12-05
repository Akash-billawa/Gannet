using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using Gannet.Core.Journal;
using Gannet.Core.SpeedGraph;

namespace Gannet.Shell;

// TASK 0.96 (F26 / PANEL-SPEED-GRAPH): the SHIPPED app composition root for the
// ADDITIVE real-time speed graph / visual-progress UI integration. UI
// integration ONLY — no new charting engine/library, no timer/polling loop, no
// new engine class, no MainWindow.xaml structural rewrite, no C1/Gate/hold, no
// rebind of existing AutomationIds (AT-13). Samples come ONLY from the existing
// DownloadRow.PropertyChanged("SpeedText") event (fed by the shipped
// NoteProgress calls); this host never fetches a speed and never invents one.
// Mirrors the 0.94/0.95 host pattern (GrabberUiHost / ToolbarResponsiveHost).
public sealed class SpeedGraphHost : IDisposable
{
    private readonly SpeedStore _store;
    private readonly SpeedGraphService _service;
    private bool _disposed;

    // Static UI-side request edge. The SpeedGraphPanel publishes a USER-INITIATED
    // display request here; MainWindow consumes it and drives the panel's graph
    // visibility through its own method — no second toggle implementation.
    // Declared as a delegate field (not a C# event) so UI code can publish,
    // mirroring ToolbarResponsiveHost.DensityChangeRequested exactly.
    public static Action<SpeedDisplayRequest>? DisplayToggleRequested;

    public SpeedGraphHost(string profileRoot, TorrentJournal journal)
    {
        _store = new SpeedStore(Path.Combine(profileRoot, "speed-graph.json"), journal);
        _service = new SpeedGraphService(_store.Load(),
            clock: () => DateTimeOffset.UtcNow, journal: journal);
        // Bridge the Core service event onto the static UI edge. The service is
        // the only producer; this host is a pure pass-through composition root.
        _service.DisplayToggleRequested += (_, request) => DisplayToggleRequested?.Invoke(request);
    }

    public SpeedGraphService Service => _service;
    public SpeedGraphConfig Config => _service.Config;
    public SpeedStore Store => _store;

    // Event-driven recording only (no fetch loop, no fabricated sample). The
    // shipped DownloadRow.SpeedText is a HumanRate string such as "--",
    // "1.2 MB/s", "512.0 KB/s", "7 B/s". A non-numeric value records the
    // no-sample flag (which never enters the bounded ring buffer).
    public SpeedSampleRecord? OnSpeedTextChanged(string rowId, string speedText)
    {
        if (_disposed) return null;
        if (!TryParseSpeedText(speedText, out var bytesPerSecond))
        {
            // "--" / empty / unrecognized: no fabricated zero in the buffer.
            return _service.RecordNoSample("speedgraph:no-sample-" + Guid.NewGuid().ToString("N"));
        }
        var now = DateTimeOffset.UtcNow;
        var record = _service.RecordSample("speedgraph:sample-" + Guid.NewGuid().ToString("N"),
            rowId, bytesPerSecond, now);
        // Bound the window on the same event — no timer, no polling cadence.
        _service.Prune(now);
        return record;
    }

    // Parses the exact HumanRate shapes produced by DownloadModels.cs. Public
    // so test-mode evidence can show the measured parse of the routed text.
    public static bool TryParseSpeedText(string? speedText, out double bytesPerSecond)
    {
        bytesPerSecond = 0d;
        if (string.IsNullOrWhiteSpace(speedText)) return false;
        var text = speedText.Trim();
        var space = text.IndexOf(' ');
        if (space <= 0) return false;
        var numberPart = text[..space].Trim();
        var unitPart = text[(space + 1)..].Trim();
        if (!double.TryParse(numberPart, NumberStyles.Float, CultureInfo.InvariantCulture, out var value)
            || value < 0d
            || double.IsNaN(value) || double.IsInfinity(value)) return false;
        double multiplier = unitPart switch
        {
            "B/s" => 1d,
            "KB/s" => 1024d,
            "MB/s" => 1024d * 1024d,
            "GB/s" => 1024d * 1024d * 1024d,
            _ => -1d
        };
        if (multiplier < 0d) return false;
        bytesPerSecond = value * multiplier;
        return true;
    }

    // User-initiated visibility only — never inferred from a speed event.
    // Returns null for master-off / invalid config / non-user source.
    public SpeedDisplayRequest? RequestDisplay(bool visible, string source)
        => _disposed ? null : _service.RequestDisplay(
            "speedgraph:display-" + Guid.NewGuid().ToString("N"), visible, source, DateTimeOffset.UtcNow);

    // Bounded window read used by the panel's built-in WPF shape rendering.
    public IReadOnlyList<SpeedSample> Snapshot() => _service.Snapshot();

    public void ApplyConfigNow(SpeedGraphConfig config)
    {
        if (_disposed) return;
        _service.ApplyConfigNow(config);
        _store.TrySave(_service.Config);
    }

    public void Dispose()
    {
        if (_disposed) return;
        _disposed = true;
        DisplayToggleRequested = null;
        _service.Dispose();
    }
}
