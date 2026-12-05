namespace Gannet.Core.Caps;

// TASK 0.81 (C1): the resolved result. Value is the number to apply (0 = unrestricted
// for max-overall-*, engine default/floor for -j). BindingSources are all contributors
// whose value equals the binding value — ties are shown, not hidden.
public sealed record EffectiveCapValue(long Value, string[] BindingSources, string BindingSource = "");
public sealed record EffectiveCaps(
    EffectiveCapValue MaxOverallUploadLimit,
    EffectiveCapValue MaxOverallDownloadLimit,
    EffectiveCapValue MaxConcurrentDownloads);
