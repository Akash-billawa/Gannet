using System;
using System.Collections.Generic;

namespace Gannet.Core.VariantPicker;

public sealed record PickerDoctorCase(
    string Id, string Test, string ConfidenceBasis, string AutonomyDefault, string Summary);

// TASK 0.91 (F13, §8 / R-91-44): Doctor cases with test / confidence / autonomy.
public static class PickerDoctor
{
    public static readonly IReadOnlyList<PickerDoctorCase> Cases = new[]
    {
        new PickerDoctorCase("manifest_parse_failure",
            "DASH manifest or HLS master playlist fails to parse", "parser result", "AdviseOnly",
            "Picker shows no tracks; existing default pipeline behavior applies."),
        new PickerDoctorCase("selection_conflict",
            "Selected track id is absent from the enumeration", "read-only enumeration metadata", "AskFirst",
            "Selection is rejected; unavailable tracks are never shown as selected."),
        new PickerDoctorCase("picker_disabled_while_expected",
            "MasterEnabled/ShowPickerOnDownload false with persisted config", "config flag + store", "AskFirst",
            "Picker inert; existing behavior applies by design."),
        new PickerDoctorCase("newer_store_version",
            "Store Version > supported", "version field", "AskFirst",
            "Newer version not understood; picker inert.")
    };
}
