using System;
using System.Collections.ObjectModel;
using System.Linq;
using Gannet.Core.Linter;

namespace Gannet.Shell.ViewModels;

// TASK 0.75 (R3): findings grouped by severity; no auto-fix action exists.
public sealed class LinterFindingViewModel
{
    public string RuleId { get; set; } = string.Empty;
    public string Severity { get; set; } = string.Empty;
    public string Evidence { get; set; } = string.Empty;
    public string SuggestedAction { get; set; } = string.Empty;
    public string SampleAge { get; set; } = string.Empty;
    public bool IsForwardStub { get; set; }
}

public sealed class LinterPanelViewModel
{
    private readonly LinterService _service;
    public ObservableCollection<LinterFindingViewModel> Findings { get; } = new();
    public string Badge { get; private set; } = "0 Block · 0 Warn · 0 Info";
    public string Status { get; private set; } = "Ready.";

    public LinterPanelViewModel(LinterService service) { _service = service; }

    public void Run()
    {
        var findings = _service.Run();
        Findings.Clear();
        foreach (var f in findings.OrderByDescending(x => x.Severity))
            Findings.Add(new LinterFindingViewModel
            {
                RuleId = f.RuleId, Severity = f.Severity.ToString(),
                Evidence = Core.Resolver.MagnetRedactor.Redact(f.EvidenceJson),
                SuggestedAction = f.SuggestedAction, SampleAge = f.SampleAge,
                IsForwardStub = f.IsForwardStub
            });
        var counts = Findings.GroupBy(f => f.Severity).ToDictionary(g => g.Key, g => g.Count());
        Badge = $"{Counts(counts, "Block")} Block · {Counts(counts, "Warn")} Warn · {Counts(counts, "Info")} Info";
        Status = $"Linter run: {Findings.Count} finding(s) — {DateTime.Now:HH:mm:ss}";
    }

    private static int Counts(System.Collections.Generic.Dictionary<string, int> d, string key)
        => d.TryGetValue(key, out var v) ? v : 0;
}
