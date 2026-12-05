using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text.Json;
using Gannet.Core.NativeToast;

namespace Gannet.Shell;

// TASK 0.99 (F29) — TEST-MODE-ONLY verification of the toast button actions.
//
// The OS banner cannot be clicked on a machine with Windows notifications
// switched off, so this hook drives the EXACT argument string each button
// carries through the shipped parser and the shipped OnNativeToastActivation
// handler, against real DownloadRow instances and real files in the isolated
// test profile. It records what actually happened (selection, status text,
// row removal, payload deletion). It never launches Explorer/an external app:
// the open-file / open-folder cases use a missing target, which the shipped
// handlers report instead of launching. Inert on normal launches.
public partial class MainWindow
{
    private static readonly JsonSerializerOptions ToastActionJson = new() { WriteIndented = true };

    internal void AutoSmokeToastActions(string report)
    {
        var r = new Dictionary<string, object?>();
        var leftovers = new List<DownloadRow>();
        try
        {
            r["HOOK"] = "NativeToastActionSmoke/AutoSmokeToastActions";
            r["HOOK_REVISION"] = "TASK-0.99/F29 (button dispatch + real row/file effects)";
            r["TEST_MODE_ENABLED"] = Gannet.Core.Engine.ProfileRoot.TestModeEnabled;
            r["PROFILE_ROOT"] = Gannet.Core.Engine.ProfileRoot.Root;
            var host = _liveSettings?.NativeToast;
            if (host is null)
            {
                r["ERR"] = "native-toast-host-not-wired";
                r["RESULT"] = "fail";
                WriteToastActionReport(report, r);
                return;
            }
            r["HOST_WIRED"] = true;

            var known = new HashSet<string>(StringComparer.Ordinal);
            DownloadRow NewRow(string name, string target)
            {
                var row = new DownloadRow
                {
                    Url = "http://smoke.invalid/" + name,
                    TargetPath = target
                };
                _manager.Rows.Add(row);
                known.Add(row.CycleId);
                leftovers.Add(row);
                return row;
            }

            var now = DateTimeOffset.UtcNow;
            var root = Gannet.Core.Engine.ProfileRoot.Root;

            // 1) Open in Gannet: selects the row, leaves it and its payload alone.
            var focusTarget = Path.Combine(root, "toast-focus.bin");
            File.WriteAllText(focusTarget, "focus");
            var focusRow = NewRow("focus", focusTarget);
            var focusParsed = NativeToastFacts.ParseActivation(
                "action=" + NativeToastFacts.ActionFocus + "&downloadId=" + focusRow.CycleId, known, now);
            r["FOCUS_PARSED"] = focusParsed.Valid;
            OnNativeToastActivation(null, focusParsed);
            r["FOCUS_SELECTED"] = ReferenceEquals(Downloads.SelectedItem, focusRow);
            r["FOCUS_ROW_PRESENT"] = _manager.Rows.Contains(focusRow);
            r["FOCUS_FILE_KEPT"] = File.Exists(focusTarget);

            // 2) Open File: missing payload -> the shipped handler reports it and
            // launches nothing.
            var missingFile = Path.Combine(root, "toast-missing-" + Guid.NewGuid().ToString("N") + ".bin");
            var openFileRow = NewRow("openfile", missingFile);
            var openFileParsed = NativeToastFacts.ParseActivation(
                "action=" + NativeToastFacts.ActionOpenFile + "&downloadId=" + openFileRow.CycleId, known, now);
            r["OPENFILE_PARSED"] = openFileParsed.Valid;
            OnNativeToastActivation(null, openFileParsed);
            r["OPENFILE_STATUS"] = StatusLine.Text;
            r["OPENFILE_REPORTED_MISSING"] =
                StatusLine.Text.Contains("File no longer exists", StringComparison.Ordinal)
                && StatusLine.Text.Contains(openFileRow.FileNameText, StringComparison.Ordinal);
            r["OPENFILE_ROW_PRESENT"] = _manager.Rows.Contains(openFileRow);

            // 3) Open Folder: missing directory -> reported, nothing launched.
            var missingDir = Path.Combine(root, "toast-no-folder-" + Guid.NewGuid().ToString("N"));
            var openFolderRow = NewRow("openfolder", Path.Combine(missingDir, "f.bin"));
            var openFolderParsed = NativeToastFacts.ParseActivation(
                "action=" + NativeToastFacts.ActionOpenFolder + "&downloadId=" + openFolderRow.CycleId, known, now);
            r["OPENFOLDER_PARSED"] = openFolderParsed.Valid;
            OnNativeToastActivation(null, openFolderParsed);
            r["OPENFOLDER_STATUS"] = StatusLine.Text;
            r["OPENFOLDER_REPORTED_MISSING"] =
                StatusLine.Text.Contains("folder no longer exists", StringComparison.OrdinalIgnoreCase);
            r["OPENFOLDER_ROW_PRESENT"] = _manager.Rows.Contains(openFolderRow);

            // 4) Delete: removes the row AND its payload through the shipped path.
            var deleteTarget = Path.Combine(root, "toast-delete-" + Guid.NewGuid().ToString("N") + ".bin");
            File.WriteAllText(deleteTarget, "delete-me");
            var deleteRow = NewRow("delete", deleteTarget);
            r["DELETE_FILE_BEFORE"] = File.Exists(deleteTarget);
            var deleteParsed = NativeToastFacts.ParseActivation(
                "action=" + NativeToastFacts.ActionDelete + "&downloadId=" + deleteRow.CycleId, known, now);
            r["DELETE_PARSED"] = deleteParsed.Valid;
            OnNativeToastActivation(null, deleteParsed);
            leftovers.Remove(deleteRow);
            r["DELETE_ROW_REMOVED"] = !_manager.Rows.Contains(deleteRow);
            r["DELETE_FILE_GONE"] = !File.Exists(deleteTarget);
            r["DELETE_STATUS"] = StatusLine.Text;

            // 5) Invalid arguments stay inert: unknown action, unknown id, no id.
            var controlRow = NewRow("control", Path.Combine(root, "toast-control.bin"));
            var badAction = NativeToastFacts.ParseActivation(
                "action=execute&downloadId=" + controlRow.CycleId, known, now);
            var unknownId = NativeToastFacts.ParseActivation(
                "action=" + NativeToastFacts.ActionDelete + "&downloadId=not-this-run", known, now);
            var noId = NativeToastFacts.ParseActivation("action=" + NativeToastFacts.ActionDelete, known, now);
            r["BAD_ACTION_REJECTED"] = !badAction.Valid;
            r["UNKNOWN_ID_REJECTED"] = !unknownId.Valid
                && unknownId.Reason == NativeToastFacts.ReasonUnknownDownload;
            r["NO_ID_REJECTED"] = !noId.Valid;
            OnNativeToastActivation(null, badAction);
            OnNativeToastActivation(null, unknownId);
            r["INVALID_LEFT_ROW"] = _manager.Rows.Contains(controlRow);

            // 6) A real OS toast for the focus row still emits with the four-button
            // XML (delivery itself needs Windows notifications enabled).
            var on = host.Config with
            {
                EnableNativeWindowsToasts = true,
                TestGroup = "Gannet-TASK-0.99-ACTIONS"
            };
            r["TRY_SAVE_ON"] = host.TrySave(on);
            var request = new NativeToastRequest(
                "toast-actions-" + Guid.NewGuid().ToString("N"),
                "Gannet toast actions",
                "Open in Gannet / Open File / Open Folder / Delete",
                focusRow.CycleId, now);
            r["EMIT_RESULT"] = host.EmitForCompletion(request);
            r["NATIVE_EMIT_COUNT"] = host.Service.NativeEmitCount;
            r["GROUP"] = NativeToastFacts.BuildGroup(host.Config);
            host.TeardownForTest();
            r["TEARDOWN_OK"] = !host.AumidExists();

            r["RESULT"] = (r["FOCUS_PARSED"] is true && r["FOCUS_SELECTED"] is true
                && r["FOCUS_ROW_PRESENT"] is true && r["FOCUS_FILE_KEPT"] is true
                && r["OPENFILE_PARSED"] is true && r["OPENFILE_REPORTED_MISSING"] is true
                && r["OPENFILE_ROW_PRESENT"] is true
                && r["OPENFOLDER_PARSED"] is true && r["OPENFOLDER_REPORTED_MISSING"] is true
                && r["OPENFOLDER_ROW_PRESENT"] is true
                && r["DELETE_PARSED"] is true && r["DELETE_FILE_BEFORE"] is true
                && r["DELETE_ROW_REMOVED"] is true && r["DELETE_FILE_GONE"] is true
                && r["BAD_ACTION_REJECTED"] is true && r["UNKNOWN_ID_REJECTED"] is true
                && r["NO_ID_REJECTED"] is true && r["INVALID_LEFT_ROW"] is true
                && r["EMIT_RESULT"] is true && r["TEARDOWN_OK"] is true) ? "pass" : "fail";
        }
        catch (Exception ex)
        {
            r["ERR"] = ex.GetType().Name + ": " + ex.Message;
            r["RESULT"] = "fail";
        }
        finally
        {
            foreach (var row in leftovers)
            {
                try { _manager.Rows.Remove(row); } catch { }
            }
        }
        WriteToastActionReport(report, r);
    }

    private static void WriteToastActionReport(string report, Dictionary<string, object?> data)
    {
        try { File.WriteAllText(report, JsonSerializer.Serialize(data, ToastActionJson)); } catch { }
    }
}
