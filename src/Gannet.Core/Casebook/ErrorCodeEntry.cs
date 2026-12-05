using System;

namespace Gannet.Core.Casebook;

// TASK 0.72 (Phase D): a single aria2 exit/error code mapped to a Gannet class,
// hold reason, Doctor card, evidence fields, confidence, one test, and autonomy
// suggestion. All fields are data so DoctorCardFactory can render deterministically.
public sealed class ErrorCodeEntry
{
    public int code { get; set; }
    public string aria2_meaning { get; set; } = string.Empty;
    public string reaadm_class { get; set; } = "Environment"; // Transient|Configuration|Payload|Environment|User|Network
    public string hold_reason { get; set; } = "needs_attention";
    public string doctor_cause { get; set; } = string.Empty;
    public string[] doctor_evidence_fields { get; set; } = Array.Empty<string>();
    public string confidence { get; set; } = "High";           // High|Medium|Low
    public string one_test { get; set; } = string.Empty;
    public string autonomy_suggestion { get; set; } = "Suggest"; // Suggest for release 1 (C7)
    public string feature { get; set; } = "F1";               // F1|F22
}
