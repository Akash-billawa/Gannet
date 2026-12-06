namespace Gannet.Core.Engine;

// TASK 0.42 (Feature F1 / A1): single decision point for "should this job
// be submitted with check-integrity=true on resume". Extracted so the rule is
// unit-testable without the UI layer.
//
// Rule (spec: Re-verify existing data and pages 6/23 - "After an unclean
// exit, Gannet forces 'On resume' verification on the next start, whatever
// the setting says"):
//   * Any unclean-exit latch forces verification, regardless of the mode.
//   * Otherwise existing data verifies when the mode is not Off (OnResume
//     default, or Always); a fresh download has nothing to verify.
public static class ReverifyDecision
{
    public static bool ShouldVerify(TorrentVerificationMode mode, bool dataExistsOnDisk, bool forceVerifyLatch)
        => forceVerifyLatch || (dataExistsOnDisk && mode != TorrentVerificationMode.Off);
}
