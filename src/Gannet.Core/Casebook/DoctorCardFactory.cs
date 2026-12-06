using System;
using System.Collections.Generic;
using System.Linq;

namespace Gannet.Core.Casebook;

// TASK 0.72 (Phase D): renders up to three Doctor diagnoses (F1) from an error
// code, each with cause, evidence, confidence, fix, autonomy and sample age.
public sealed record DoctorCard(int Code, string Cause, string Evidence, string Confidence,
    string Fix, string Autonomy, string SampleAge);

public static class DoctorCardFactory
{
    public static IReadOnlyList<DoctorCard> Build(int code, string? sampleAge = null, string? fix = null)
    {
        var e = Aria2ErrorCodeCasebook.Lookup(code);
        var age = string.IsNullOrWhiteSpace(sampleAge) ? "as of unknown" : sampleAge;
        var evidence = string.Join(", ", e.doctor_evidence_fields);
        return new[]
        {
            new DoctorCard(e.code, e.doctor_cause, evidence, e.confidence,
                fix ?? "Review the evidence fields and choose a safe next step",
                e.autonomy_suggestion, age)
        }.Take(3).ToList();
    }
}
