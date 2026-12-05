using System;
using System.Collections.Generic;
using System.Linq;

namespace Gannet.Core.Doctor;

// TASK 0.76 (D3): rank local causes above swarm, confidence-first, cap at 3.
public static class DiagnosisRanker
{
    private static int Rank(Diagnosis d) => (d.local ? 100 : 0) + d.confidence switch
    {
        "High" => 30, "Medium" => 20, _ => 10
    };

    public static (IReadOnlyList<Diagnosis> Top, IReadOnlyList<Diagnosis> More, string Summary) Rank(
        IReadOnlyList<Diagnosis> diagnoses)
    {
        var ordered = diagnoses.OrderByDescending(Rank).ToList();
        var top = ordered.Take(3).ToList();
        var more = ordered.Skip(3).ToList();
        var first = top.FirstOrDefault();
        var summary = first is null
            ? "No diagnosis available."
            : first.local
                ? "Rule out your own side first: " + first.cause + "."
                : "Likely torrent-side: " + first.cause + ".";
        return (top, more, summary);
    }

    public static DoctorCard BuildCard(string torrentId, DoctorContext context)
    {
        var all = DoctorEvaluator.Diagnose(context);
        var ranked = Rank(all);
        return new DoctorCard(torrentId, ranked.Top, ranked.Summary);
    }
}
