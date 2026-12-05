namespace Gannet.Shell;

// TASK 0.48 (Feature F7 / B5, spec page 6, 0Q-03): process-wide slot for the
// one-time bundled-aria2c capability probe. Set once at startup by MainWindow
// (via Aria2CapabilityProbe.ProbeOrLoadCached, cached by sha256 of the
// binary); read by the per-torrent option builder path (DownloadManager)
// and by SettingsDialog to hide unsupported File-allocation choices.
internal static class Aria2EngineCapabilityCache
{
    internal static Gannet.Core.Engine.Aria2EngineCapabilities? Current { get; set; }
}
