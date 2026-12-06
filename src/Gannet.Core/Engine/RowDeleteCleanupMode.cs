namespace Gannet.Core.Engine;

// TASK 0.55 (Feature F14 / B8, spec - "Orphaned .aria2 Cleanup Tool &
// 3-Choice Row Delete"):
// What happens to the files on disk when a row is removed.
//   0 = Cancel                     - zero action (the dialog's Cancel button).
//   1 = NeitherKeepAllFiles        - row is removed from the list; no file is touched.
//   2 = ControlFileOnly            - only the aria2 control file (.aria2) is deleted.
//   3 = PayloadAndControlFile      - payload data and the control file are deleted.
public enum RowDeleteCleanupMode
{
    Cancel = 0,
    NeitherKeepAllFiles = 1,
    ControlFileOnly = 2,
    PayloadAndControlFile = 3
}
