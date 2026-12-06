using System;
using System.Collections.Generic;

namespace Gannet.Core.ToolbarResponsive;

// TASK 0.95 (F17) — ADDITIVE UI integration over the ALREADY-SHIPPED
// responsive toolbar (MainWindow.xaml.cs SizeChanged → ToolbarDensityTier →
// ApplyToolbar). Adds only a DpiChanged subscription + user affordance + proof.
// No new layout engine, no MainWindow rewrite, no polling (AD-95-01).
public enum ToolbarDensityPreference { Normal = 0, Compact = 1 }

public sealed record ToolbarResponsiveConfig(
    int Version = 1,
    bool MasterEnabled = true,
    ToolbarDensityPreference DefaultDensity = ToolbarDensityPreference.Normal)
{
    public static ToolbarResponsiveConfig Default => new();

    public IReadOnlyList<string> Validate()
    {
        var errors = new List<string>();
        if (Version < 1) errors.Add("version<1");
        if (!Enum.IsDefined(DefaultDensity)) errors.Add("density_invalid");
        return errors;
    }

    public bool IsValid => Validate().Count == 0;
}

public sealed record ToolbarDensityRequest(
    string RequestId,
    ToolbarDensityPreference RequestedDensity,
    string Source,
    DateTimeOffset AtUtc);

public sealed record ToolbarAdaptationRecord(
    string EventId,
    string Trigger,
    double Width,
    string Status,
    DateTimeOffset AtUtc);

public static class ToolbarFacts
{
    public const string TriggerSize = "size";
    public const string TriggerDpi = "dpi";
    public const string StatusAdapted = "adapted";
    public const string StatusRejected = "rejected";

    public const string HonestLimitsDisclosure =
        "Size-based responsive toolbar density is ALREADY SHIPPED: MainWindow handles SizeChanged → " +
        "ToolbarDensityTier (Full/Compact/IconOnly) → ApplyToolbar. This feature adds ONLY a DpiChanged " +
        "WPF event subscription that calls that existing adaptation path, a user-initiated density " +
        "affordance reusing the existing toggle/store, and honest evidence. No new layout engine, no " +
        "rewrite of MainWindow.xaml, no new theme engine, no continuous polling loop, and no rebind of " +
        "existing AutomationIds (AT-13). Density changes are user-initiated, never automatically inferred. " +
        "Layout adaptation is strictly event-driven (SizeChanged/DpiChanged) and bounded to the existing " +
        "toolbar capacity — core icons are preserved.";

    public static readonly string[] JournalKinds =
    {
        "toolbar.density_changed", "toolbar.size_adapted", "toolbar.dpi_adapted",
        "toolbar.config_changed", "toolbar.flag_changed", "toolbar.recovered", "toolbar.invalid_store"
    };
}
