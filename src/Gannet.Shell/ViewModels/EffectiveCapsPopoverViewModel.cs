using System;
using System.Collections.ObjectModel;
using Gannet.Core.Caps;

namespace Gannet.Shell.ViewModels;

public sealed class CapContributorRow
{
    public string Source { get; set; } = "";
    public string Priority { get; set; } = "";
    public string Value { get; set; } = "";
    public bool Binding { get; set; }
}

// TASK 0.81 (C1 / R6): read-only display of composed caps and their contributors.
public sealed class EffectiveCapsPopoverViewModel
{
    public ObservableCollection<CapContributorRow> Upload { get; } = new();
    public ObservableCollection<CapContributorRow> Download { get; } = new();
    public ObservableCollection<CapContributorRow> Concurrent { get; } = new();
    public string UploadEffective { get; private set; } = "0 (unrestricted)";
    public string DownloadEffective { get; private set; } = "0 (unrestricted)";
    public string ConcurrentEffective { get; private set; } = "5";
    public string ForwardNote { get; } =
        "Live contributors: user-explicit (HARD), active profile (MEDIUM), synthetic test sources. " +
        "Latency is already handled (ignored for -j). Future contributors appear when their " +
        "features ship: latency controller (F4), rules (F18), scheduler (F19), watchdog (F25).";

    public void Load(EffectiveCaps caps, System.Collections.Generic.IReadOnlyList<CapContributor>? contributors = null)
    {
        Upload.Clear(); Download.Clear(); Concurrent.Clear();
        UploadEffective = Format(caps.MaxOverallUploadLimit.Value, false);
        DownloadEffective = Format(caps.MaxOverallDownloadLimit.Value, false);
        ConcurrentEffective = Format(caps.MaxConcurrentDownloads.Value, true);
        if (contributors is null) return;
        foreach (var c in contributors)
        {
            var baseRow = new CapContributorRow
            {
                Source = c.SourceId, Priority = c.PriorityClass.ToString(),
                Value = c.MaxOverallUploadLimit.ToString(),
                Binding = Array.IndexOf(caps.MaxOverallUploadLimit.BindingSources, c.SourceId) >= 0
            };
            Upload.Add(baseRow);
            Download.Add(new CapContributorRow
            {
                Source = c.SourceId, Priority = c.PriorityClass.ToString(),
                Value = c.MaxOverallDownloadLimit.ToString(),
                Binding = Array.IndexOf(caps.MaxOverallDownloadLimit.BindingSources, c.SourceId) >= 0
            });
            Concurrent.Add(new CapContributorRow
            {
                Source = c.SourceId, Priority = c.PriorityClass.ToString(),
                Value = c.MaxConcurrentDownloads.ToString(),
                Binding = Array.IndexOf(caps.MaxConcurrentDownloads.BindingSources, c.SourceId) >= 0
            });
        }
    }

    private static string Format(long v, bool isConcurrent)
        => v == 0 ? (isConcurrent ? "engine default" : "0 (unrestricted)") : v.ToString();
}
