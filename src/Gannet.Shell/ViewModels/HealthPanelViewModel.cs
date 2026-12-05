using System;
using System.Collections.Generic;
using System.Linq;
using Gannet.Core.Health;

namespace Gannet.Shell.ViewModels;

// TASK 0.86 (F12): PANEL-HEALTH view model. Read-only diagnostics — factor
// breakdown, confidence, score age, on-demand piece availability (inspector
// only, never background), and the verbatim honest-limits text.
public sealed class HealthPanelViewModel
{
    private string _badge = "—";
    private string _confidence = "None";
    private string _age = "no score";
    private IReadOnlyList<HealthFactorRow> _factors = Array.Empty<HealthFactorRow>();
    private string _pieceAvailability = "On-demand only — click Refresh to read peer piece maps for this torrent.";
    private string _pieceDetail = "";

    public string Badge => _badge;
    public string Confidence => _confidence;
    public string Age => _age;
    public IReadOnlyList<HealthFactorRow> Factors => _factors;
    public bool HasFactors => !HealthPanelText.ShouldShowFactorsEmpty(_factors.Count);
    public string FactorsEmptyMessage => "No score yet - no torrent rows were observed, so there are no factor values to show.";
    public string PieceAvailability { get => _pieceAvailability; set => _pieceAvailability = value; }
    public string PieceDetail => _pieceDetail;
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

    public void SetPieceStatus(string availability, string detail)
    {
        _pieceAvailability = availability;
        _pieceDetail = detail;
    }

    public void UpdatePiece(PieceAvailabilityResult? result)
    {
        if (result is null)
        {
            _pieceAvailability = "No live torrent engine was available for an on-demand read.";
            _pieceDetail = "No background retry was started; refresh again when the torrent is running.";
            return;
        }

        if (!string.IsNullOrWhiteSpace(result.ReadError))
        {
            _pieceAvailability = result.ReadError;
            _pieceDetail = "This was a single on-demand read for the selected torrent; no background poll was started.";
            return;
        }

        if (result.ObservedPeers == 0)
        {
            _pieceAvailability = "No connected peers reported for this torrent.";
            _pieceDetail = "The on-demand read completed, but there are no peer piece maps to compare.";
            return;
        }

        var peers = result.ObservedPeers == 1 ? "peer" : "peers";
        var maxCopies = result.MaxCopies == 1 ? "copy" : "copies";
        var total = result.TotalPieces > 0 ? result.TotalPieces.ToString() : "?";
        _pieceAvailability = result.TotalPieces > 0
            ? $"{result.ObservedPeers} {peers} · {result.PiecesWithAnyCopy}/{total} pieces with at least one copy · {result.MissingPieces} missing · max {result.MaxCopies} {maxCopies}"
            : $"{result.ObservedPeers} {peers} · {result.PiecesWithAnyCopy} pieces with at least one copy · piece count unavailable";

        if (result.ObservedPieceCounts.Count == 0)
        {
            _pieceDetail = "Connected peers reported no piece maps; availability is unknown for this read.";
            return;
        }

        var distribution = result.ObservedPieceCounts.Values
            .GroupBy(count => count)
            .OrderBy(group => group.Key)
            .Take(6)
            .Select(group => $"{group.Key} {(group.Key == 1 ? "copy" : "copies")}: {group.Count()} {(group.Count() == 1 ? "piece" : "pieces")}");
        _pieceDetail = string.Join(" · ", distribution)
            + " · on-demand read at "
            + result.AsOfUtc.ToLocalTime().ToString("HH:mm:ss", System.Globalization.CultureInfo.InvariantCulture);
    }
}

public sealed record HealthFactorRow(string Name, string Weight, string Value, string Contribution);

internal static class HealthPanelText
{
    internal const string AgeSeparator = "  |  ";

    internal static string ConfidenceLabel(string? confidence) =>
        string.IsNullOrWhiteSpace(confidence)
            ? "Confidence: None"
            : "Confidence: " + confidence.Trim();

    internal static string AgeLabel(string? age) =>
        string.IsNullOrWhiteSpace(age)
            ? string.Empty
            : AgeSeparator + age.Trim();

    internal static bool ShouldShowFactorsEmpty(int factorCount) => factorCount <= 0;
}
