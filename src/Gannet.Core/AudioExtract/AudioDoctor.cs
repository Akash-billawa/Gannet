using System.Collections.Generic;

namespace Gannet.Core.AudioExtract;

public sealed record AudioDoctorCase(
    string Id, string Test, string ConfidenceBasis, string AutonomyDefault, string Summary);

// TASK 0.92 (F14, §8 / R-92-40): Doctor cases with test / confidence / autonomy.
public static class AudioDoctor
{
    public static readonly IReadOnlyList<AudioDoctorCase> Cases = new[]
    {
        new AudioDoctorCase("ffmpeg_unavailable",
            "Bundled ffmpeg not found via ResolveFfmpegDir", "DashMuxer.CanExtractAudio()", "AdviseOnly",
            "Only .m4a is offered; .mp3 not shown as selected; shipped m4a-bytes-to-.mp3 limit disclosed."),
        new AudioDoctorCase("drm_protected_stream",
            "Manifest/playlist is DRM-protected", "shipped DRM refusal path", "AdviseOnly",
            "Extraction refused with 'DRM-protected stream (not supported)'; no bypass attempted."),
        new AudioDoctorCase("conversion_failed",
            "Shipped DashMuxer.ExtractAudio failed", "conversion result", "AskFirst",
            "No new converter is invoked; failure reported, no partial file claimed."),
        new AudioDoctorCase("quick_action_disabled_while_expected",
            "MasterEnabled=false with persisted config", "config flag + store", "AskFirst",
            "Quick-action inert; existing default behavior applies by design."),
        new AudioDoctorCase("newer_store_version",
            "Store Version > supported", "version field", "AskFirst",
            "Newer version not understood; quick-action inert.")
    };
}
