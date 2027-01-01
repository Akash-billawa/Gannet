using Gannet.Core.Updates;

namespace Gannet.Shell.Services;

// FF-0012: decides whether the startup automatic update check may open the
// Updates window. A launch that is already busy elsewhere - the smoke harness
// replay, a smoke launch, an isolated test run, a tray/background start or a
// CLI download - stays silent, so the window only appears when a person
// actually opened Gannet and a signed update was found.
public static class StartupUpdateWindowPolicy
{
    public static bool ShouldShow(bool ignoreSmokeMode, bool smokeMode, bool testMode,
        bool backgroundLaunch, bool startupHasDownloadRequest, UpdateCheckOutcome outcome)
        => !ignoreSmokeMode
           && !smokeMode
           && !testMode
           && !backgroundLaunch
           && !startupHasDownloadRequest
           && outcome == UpdateCheckOutcome.UpdateAvailable;
}
