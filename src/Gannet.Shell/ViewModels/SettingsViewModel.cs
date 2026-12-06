using System;
using System.Collections.ObjectModel;
using System.Linq;
using Gannet.Core.Overrides;
using Gannet.Core.Settings;

namespace Gannet.Shell.ViewModels;

public sealed class SettingOptionRow
{
    public string Option { get; set; } = "";
    public string? Value { get; set; }
    public string Category { get; set; } = "";
    public string Source { get; set; } = "Default";
    public string Class { get; set; } = "";
    public string Badge { get; set; } = "";
    public string EditValue { get; set; } = "";
}

public sealed class SettingsViewModel
{
    private readonly SettingsService _service;

    public SettingsViewModel(SettingsService service)
    {
        _service = service;
        Options = new ObservableCollection<SettingOptionRow>();
    }

    public ObservableCollection<SettingOptionRow> Options { get; }
    public string Status { get; set; } = "Ready.";

    public void Load()
    {
        Options.Clear();
        foreach (var r in _service.ReadBackAll())
        {
            var cls = OptionClassification.ClassifyGlobal(r.Option);
            var badge = cls == OptionClass.ADD_ONLY ? "applies to new downloads"
                : cls == OptionClass.RESTART_FRESH ? "on next add"
                : cls == OptionClass.RESTART_RESUME ? "restart applies"
                : "";
            Options.Add(new SettingOptionRow
            {
                Option = r.Option,
                Value = r.Value is null ? "(unset)" : r.Value,
                EditValue = r.Value ?? "",
                Category = CategoryOf(r.Option),
                Source = r.Source.ToString(),
                Class = cls.ToString(),
                Badge = badge
            });
        }
        Status = $"Read back {Options.Count} options.";
    }

    public string ApplyLive(string option, string value)
    {
        var r = _service.ApplyLive(option, value);
        Status = $"{option}: {r.Status} ({r.Reason})";
        var row = Options.FirstOrDefault(o => o.Option == option);
        if (row is not null && r.ReadBack is not null) { row.Value = r.ReadBack; row.Source = "User"; }
        return Status;
    }

    private static string CategoryOf(string option)
    {
        if (option.StartsWith("bt-")) return "BitTorrent";
        if (option.Contains("download-limit") || option.Contains("upload-limit") || option.Contains("speed")) return "Bandwidth";
        if (option.Contains("seed") || option == "seed-ratio" || option == "seed-time") return "Seeding";
        if (option.Contains("dht") || option.Contains("peer") || option.Contains("tracker") || option.Contains("connection")) return "Connection";
        if (option is "dir" or "out" or "index-out" or "file-allocation") return "Filesystem";
        if (option.Contains("notification") || option.Contains("log")) return "Notifications";
        return "Network";
    }
}
