using System;
using System.Collections.ObjectModel;
using System.Linq;
using Gannet.Core.Doctor;

namespace Gannet.Shell.ViewModels;

public sealed class DoctorDiagnosisViewModel
{
    public string Cause { get; set; } = string.Empty;
    public string Confidence { get; set; } = string.Empty;
    public string Evidence { get; set; } = string.Empty;
    public string SuggestedAction { get; set; } = string.Empty;
    public string OneTest { get; set; } = string.Empty;
    public string Autonomy { get; set; } = string.Empty;
    public string SampleAge { get; set; } = string.Empty;
    public string ForwardRef { get; set; } = string.Empty;
    public bool CanRunTest { get; set; }
}

// TASK 0.76 (D5): read-only Doctor card. No auto-fix button by design.
public sealed class DoctorCardViewModel
{
    private readonly DoctorService _service;
    public ObservableCollection<DoctorDiagnosisViewModel> Diagnoses { get; } = new();
    public string Verdict { get; private set; } = string.Empty;
    public string Status { get; private set; } = "Ready.";

    public DoctorCardViewModel(DoctorService service) { _service = service; }

    public void Evaluate(string torrentId, DoctorContext context)
    {
        var card = _service.Card(torrentId, context);
        Diagnoses.Clear();
        foreach (var d in card.diagnoses)
            Diagnoses.Add(new DoctorDiagnosisViewModel
            {
                Cause = d.cause, Confidence = d.confidence,
                Evidence = Gannet.Core.Resolver.MagnetRedactor.Redact(d.evidenceJson),
                SuggestedAction = d.suggestedAction, OneTest = d.oneTest,
                Autonomy = d.autonomySuggestion,
                SampleAge = $"as of {d.sampleAgeS:0} s ago",
                ForwardRef = d.forwardRef ?? string.Empty,
                CanRunTest = _service.OneTests.Has(d.oneTest)
                    && !d.oneTest.Contains("RaiseLimit", StringComparison.OrdinalIgnoreCase)
                    && !d.oneTest.Contains("RecheckIntegrity", StringComparison.OrdinalIgnoreCase)
            });
        Verdict = card.verdictSummary;
        Status = $"Doctor: {Diagnoses.Count} diagnosis/diagnoses — {DateTime.Now:HH:mm:ss}";
    }

    public string RunTest(string testId, DoctorContext context)
    {
        var r = _service.RunTest(testId, context);
        Status = $"{testId}: {(r.Passed ? "PASS" : "not passed")} ({r.ElapsedMs} ms)";
        return Status;
    }
}
