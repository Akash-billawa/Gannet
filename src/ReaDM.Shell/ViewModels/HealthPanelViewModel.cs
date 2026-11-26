using System;
using System.Collections.Generic;
using System.Linq;
using ReaDM.Core.Health;

namespace ReaDM.Shell.ViewModels;

// TASK 0.86 (F12): PANEL-HEALTH view model. Read-only diagnostics — factor
// breakdown, confidence, score age, on-demand piece availability (inspector
// only, never background), and the verbatim honest-limits text.
public sealed class HealthPanelViewModel
{
    private string _badge = "—";
    private string _confidence = "None";
    private string _age = "no score";
    private IReadOnlyList<HealthFactorRow> _factors = Array.Empty<HealthFactorRow>();
    private string _pieceAvailability = "On-demand only — click Refresh to read bitfields for this torrent.";

    public string Badge => _badge;
    public string Confidence => _confidence;
    public string Age => _age;
    public IReadOnlyList<HealthFactorRow> Factors => _factors;
    public string PieceAvailability { get => _pieceAvailability; set => _pieceAvailability = value; }
    public string HonestLimits => HealthFacts.ScoreDisclosure + " " + HealthFacts.HonestLimitsDisclosure;

    public void Update(HealthScoreResult? result)
    {
        if (result is null) { _badge = "—"; _confidence = "None"; _age = "no score"; _factors = Array.Empty<HealthFactorRow>(); return; }
        var view = HealthBadgeView.From(result);
        _badge = view.ScoreText ?? "—";
        _confidence = result.Confidence.ToString();
        _age = view.AgeText;
        _factors = result.Factors.Select(f => new HealthFactorRow(
            f.Name,
            f.Weight.ToString("0.00", System.Globalization.CultureInfo.InvariantCulture),
            f.NormalizedValue?.ToString("0.00", System.Globalization.CultureInfo.InvariantCulture) ?? "Unknown",
            f.IsUnknown ? "—" : f.Contribution.ToString("0.0", System.Globalization.CultureInfo.InvariantCulture))).ToList();
    }
}

public sealed record HealthFactorRow(string Name, string Weight, string Value, string Contribution);
