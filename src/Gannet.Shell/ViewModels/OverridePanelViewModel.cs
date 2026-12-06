using System;
using System.Collections.ObjectModel;
using System.Linq;
using Gannet.Core.Overrides;

namespace Gannet.Shell.ViewModels;

// TASK 0.74 (R6): read-mostly VM for the per-torrent override panel.
public sealed class OverrideRowViewModel
{
    public string Option { get; set; } = string.Empty;
    public string Value { get; set; } = string.Empty;
    public string Mode { get; set; } = "Inherit";
    public string Source { get; set; } = "Inherit(profile)";
    public string Class { get; set; } = "";
    public string Receipt { get; set; } = "—";
    public bool IsLocked { get; set; }
}

public sealed class OverridePanelViewModel
{
    private readonly OverrideService _service;
    private readonly string _identityKey;
    private readonly string _gid;

    public ObservableCollection<OverrideRowViewModel> Rows { get; } = new();
    public string Status { get; private set; } = "Ready.";

    public OverridePanelViewModel(OverrideService service, string identityKey, string gid)
    {
        _service = service; _identityKey = identityKey; _gid = gid;
        Refresh();
    }

    public string IdentityKey => _identityKey;

    public void Refresh()
    {
        Rows.Clear();
        var visible = OptionClassification.LivePerTorrent
            .Concat(new[] { "dir", "bt-tracker", "bt-tracker-interval", "bt-stop-timeout", "seed-ratio", "seed-time" })
            .Distinct();
        foreach (var option in visible)
        {
            var row = _service.Store.Get(_identityKey, option);
            var lineage = _service.Lineage.Resolve(_identityKey, option, "0");
            var receipts = _serviceLineageReceipts(option);
            Rows.Add(new OverrideRowViewModel
            {
                Option = option,
                Value = row?.value ?? lineage.Effective,
                Mode = row?.Mode.ToString() ?? "Inherit",
                Source = lineage.Source,
                Class = OptionClassification.Classify(option).ToString(),
                Receipt = receipts,
                IsLocked = row?.Mode == OverrideMode.Locked
            });
        }
    }

    private string _receiptText = "—";
    private string _serviceLineageReceipts(string option) => option == _lastReceiptOption ? _receiptText : "—";
    private string? _lastReceiptOption;

    public string Set(string option, string value)
    {
        var r = _service.Store.Set(_identityKey, option, value, "user", "reaadm-panel");
        Status = r is null ? "Value rejected (tracker_rate_limit)." : $"Set {option}={value}";
        Refresh();
        return Status;
    }

    public string Lock(string option)
    {
        _service.Store.Lock(_identityKey, option);
        Status = $"Locked {option}.";
        Refresh();
        return Status;
    }

    public string Unlock(string option)
    {
        _service.Store.Unlock(_identityKey, option);
        Status = $"Unlocked {option} (Gate-journaled).";
        Refresh();
        return Status;
    }

    public string RunDriftPoll()
    {
        var results = _service.RunDriftPoll(_identityKey, _gid, false);
        var drifted = results.Count(r => r?.Drifted == true);
        Status = $"Drift poll: {drifted} drifted / {results.Count} checked — {DateTime.Now:HH:mm:ss}";
        Refresh();
        return Status;
    }

    public string Apply(string option, string value, bool active, bool isPrivate)
    {
        var r = _service.Apply(_identityKey, _gid, option, value, active, isPrivate, DateTimeOffset.UtcNow);
        _lastReceiptOption = option;
        _receiptText = $"{r.Status}: intended={r.Intended} read_back={r.ReadBack ?? "—"} ({r.Message})";
        Status = _receiptText;
        Refresh();
        return Status;
    }
}
