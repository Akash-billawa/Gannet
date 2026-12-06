using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Threading.Tasks;
using Gannet.Core.PiecePriority;

namespace Gannet.Shell;

// TASK 0.87 (F6) — TEST-MODE-ONLY smoke trigger for REAL-ENGINE evidence.
//
// DISCLOSURE: this file and the small dispatch edit in App.xaml.cs are the ONLY
// production changes made for the evidence package. Every member here is inert
// in a normal run: AutoSmokePiece is called exclusively from App.OnStartup when
// BOTH --test-mode (isolated disposable profile, fail-closed) AND the
// --smoke-piece-report CLI switch are present. Normal launches never execute any
// code in this file. No C1 registration, no Gate bypass, no new polling loop, no
// payload deletion. The applies driven here go through the SHIPPED composition
// root (SettingsService.Piece -> PiecePriorityService.Gate -> ApplyPublished ->
// DownloadManager.PiecePriorityHook -> real aria2c write/restart), so the DP is a
// real-engine proof, not a harness-composed trace.
public partial class MainWindow
{
    internal async void AutoSmokePiece(
        string report,
        string url,
        string? dir,
        string mode,
        bool isPrivate,
        bool secondApply,
        bool engineDown)
    {
        var lines = new List<string>();
        try
        {
            lines.Add("HOOK=PiecePrioritySmoke/AutoSmokePiece");
            lines.Add("MODE_ARG=" + mode);
            lines.Add("PRIVATE_ARG=" + isPrivate.ToString(CultureInfo.InvariantCulture));
            lines.Add("SECOND_ARG=" + secondApply.ToString(CultureInfo.InvariantCulture));
            lines.Add("ENGINE_DOWN_ARG=" + engineDown.ToString(CultureInfo.InvariantCulture));

            if (_liveSettings?.Piece is null)
            {
                lines.Add("ERR=piece-host-not-wired");
                SmokeWrite(report, lines);
                return;
            }

            // Add the REAL torrent through the SHIPPED File-Info dialog path
            // (identical to the 0.86 shipped-app proof): the dialog parses the
            // .torrent, builds the torrent row and submits it to the real engine.
            // Do NOT use AddFromUrlAsync here - that treats the .torrent URL as a
            // plain file and yields no torrent gid.
            AutoSmokeInfoDialog(url, dir, null);
            DownloadRow? row = null;
            var waited = 0;
            while (waited < 400)
            {
                await Task.Delay(100);
                waited++;
                row = _manager.Rows.FirstOrDefault(r => r.StreamType == "torrent"
                    && !string.IsNullOrEmpty(r.Aria2Gid));
                if (row is not null) break;
            }
            lines.Add($"WAIT_TICKS={waited}");
            if (row is null)
            {
                lines.Add("ERR=no-torrent-row");
                SmokeWrite(report, lines);
                return;
            }
            lines.Add($"STATE_INITIAL={row.State}");
            lines.Add($"GID_INITIAL={row.Aria2Gid}");
            lines.Add($"FILESIZE={row.TotalSize.ToString(CultureInfo.InvariantCulture)}");
            lines.Add($"ISPRIVATE_ROW={row.TorrentIsPrivate.ToString(CultureInfo.InvariantCulture)}");
            var pidBefore = SharedAria2Engine.TryGet()?.ProcessId ?? -1;
            lines.Add($"ENGINE_PID_BEFORE={pidBefore.ToString(CultureInfo.InvariantCulture)}");

            var gid = row.Aria2Gid;
            long? fileSize = row.TotalSize > 0 ? row.TotalSize : null;
            var sequential = string.Equals(mode, "Sequential", StringComparison.OrdinalIgnoreCase);
            var pm = sequential || string.Equals(mode, "HeadTail", StringComparison.OrdinalIgnoreCase)
                ? PieceMode.HeadTail : PieceMode.RarestFirst;
            // Payload presence BEFORE the Gate-routed apply/restart (G1 / N7).
            lines.Add($"PAYLOAD_EXISTS_BEFORE={File.Exists(row.TargetPath).ToString(CultureInfo.InvariantCulture)}");
            if (File.Exists(row.TargetPath))
                lines.Add($"PAYLOAD_BYTES_BEFORE={new FileInfo(row.TargetPath).Length.ToString(CultureInfo.InvariantCulture)}");

            if (engineDown)
            {
                // Real engine-down: kill the shipped app's OWN aria2c child, then
                // drive an apply. The Gate still evaluates via the real service;
                // the shipped write path is a no-op with no engine (no gid change,
                // no option written, no restart, no payload deletion).
                try
                {
                    var proc = Process.GetProcessById(pidBefore);
                    lines.Add($"ENGINE_EXITED_BEFORE_KILL={proc.HasExited.ToString(CultureInfo.InvariantCulture)}");
                    proc.Kill(true);
                }
                catch (Exception ex) { lines.Add("ENGINE_KILL_NOTE=" + ex.GetType().Name); }
                await Task.Delay(1500);
                lines.Add($"ENGINE_PID_AFTER={pidBefore.ToString(CultureInfo.InvariantCulture)}");
            }

            if (!string.IsNullOrEmpty(gid))
            {
                var r1 = _liveSettings.Piece.ApplyMode(gid, fileSize, pm, isPrivate, sequential);
                AppendResult(lines, "R1", r1);
                lines.Add($"APPLY_REQUEST_COUNT={_liveSettings.Piece.Service.ApplyRequestCount.ToString(CultureInfo.InvariantCulture)}");
                lines.Add($"APPLIED_COUNT={_liveSettings.Piece.Service.AppliedCount.ToString(CultureInfo.InvariantCulture)}");
                lines.Add($"BLOCKED_COUNT={_liveSettings.Piece.Service.BlockedCount.ToString(CultureInfo.InvariantCulture)}");

                if (secondApply)
                {
                    // Immediate second apply for the same torrent: Gate cool-down
                    // must suppress it (reason=cooldown-active, no 2nd engine write).
                    var r2 = _liveSettings.Piece.ApplyMode(gid, fileSize, pm, isPrivate, sequential);
                    AppendResult(lines, "R2", r2);
                    lines.Add($"APPLY_REQUEST_COUNT_AFTER2={_liveSettings.Piece.Service.ApplyRequestCount.ToString(CultureInfo.InvariantCulture)}");
                    lines.Add($"APPLIED_COUNT_AFTER2={_liveSettings.Piece.Service.AppliedCount.ToString(CultureInfo.InvariantCulture)}");
                }
            }
            else
            {
                lines.Add("ERR=no-gid");
            }

            // The shipped ApplyPublished hook runs the write/restart in Task.Run;
            // let it settle and record the final gid + payload presence.
            await Task.Delay(engineDown ? 2000 : 6000);
            lines.Add($"GID_FINAL={row.Aria2Gid}");
            lines.Add($"STATE_FINAL={row.State}");
            lines.Add($"PAYLOAD_EXISTS={File.Exists(row.TargetPath).ToString(CultureInfo.InvariantCulture)}");
            lines.Add($"PAYLOAD_PATH={row.TargetPath}");
            if (File.Exists(row.TargetPath))
                lines.Add($"PAYLOAD_BYTES={new FileInfo(row.TargetPath).Length.ToString(CultureInfo.InvariantCulture)}");
            lines.Add("DONE=1");
        }
        catch (Exception ex)
        {
            lines.Add("ERR=" + ex.GetType().Name + ": " + ex.Message);
        }
        SmokeWrite(report, lines);
    }

    private static void AppendResult(List<string> lines, string tag, PieceApplyResult r)
    {
        lines.Add($"{tag}_TORRENT_ID={r.TorrentId}");
        lines.Add($"{tag}_MODE={r.Mode}");
        lines.Add($"{tag}_HEAD_BYTES={r.HeadBytes?.ToString(CultureInfo.InvariantCulture) ?? "(null)"}");
        lines.Add($"{tag}_TAIL_BYTES={r.TailBytes?.ToString(CultureInfo.InvariantCulture) ?? "(null)"}");
        lines.Add($"{tag}_VALUE={r.PrioritizeValue}");
        lines.Add($"{tag}_RESTART_REQUIRED={r.RestartRequired.ToString(CultureInfo.InvariantCulture)}");
        lines.Add($"{tag}_APPLIED={r.Applied.ToString(CultureInfo.InvariantCulture)}");
        lines.Add($"{tag}_STATUS={r.Status}");
        lines.Add($"{tag}_GATE_REASON={r.GateReason}");
        lines.Add($"{tag}_SIZE_DEFERRED={r.SizeDeferred.ToString(CultureInfo.InvariantCulture)}");
        lines.Add($"{tag}_SEQ_APPROX={r.SequentialApproximation.ToString(CultureInfo.InvariantCulture)}");
        lines.Add($"{tag}_AS_OF_UTC={r.AsOfUtc:O}");
        lines.Add($"{tag}_DISCLOSURE={r.Disclosure}");
    }
}
