#if DEBUG
using System.IO;
using System.Text.Json;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Windows.Threading;
using Gannet.Core.Engine;

namespace Gannet.Shell;

public partial class MainWindow
{
    internal async void AutoSmokeStatePreview(string state, int dpi, string pngPath, bool expanded, bool hold = false)
    {
        var previousStartView = _settings.ProgressStartView;
        var previousExpanded = _settings.ProgressDetailsExpanded;
        DispatcherTimer? ticker = null;
        DownloadRow? row = null;
        DownloadProgressDialog? dialog = null;

        try
        {
            _settings.ProgressStartView = "show";
            _settings.ProgressDetailsExpanded = expanded;

            var normalizedState = (state ?? string.Empty).Trim().ToLowerInvariant();
            DownloadState targetState;
            switch (normalizedState)
            {
                case "downloading":
                    targetState = DownloadState.Running;
                    break;
                case "queued":
                    targetState = DownloadState.Queued;
                    break;
                case "reconnecting":
                    targetState = DownloadState.Running;
                    break;
                case "finalizing":
                    targetState = DownloadState.Running;
                    break;
                case "verifying":
                    targetState = DownloadState.Running;
                    break;
                case "graph":
                    targetState = DownloadState.Running;
                    break;
                case "seeding":
                    targetState = DownloadState.Seeding;
                    break;
                case "after":
                    targetState = DownloadState.Running;
                    break;
                default:
                    var unknownDir = Path.GetDirectoryName(pngPath);
                    if (!string.IsNullOrWhiteSpace(unknownDir))
                    {
                        Directory.CreateDirectory(unknownDir);
                    }
                    File.WriteAllText(pngPath + ".done", "ERROR unknown state");
                    return;
            }

            var previewDir = Path.Combine(Path.GetTempPath(), "gannet-preview");
            Directory.CreateDirectory(previewDir);

            const long totalBytes = 16L * 1024 * 1024;
            const long sixMib = 6L * 1024 * 1024;
            const long twoMib = 2L * 1024 * 1024;
            const long fifteenMib = 15L * 1024 * 1024;

            var graphDownloadSamples = new double[60];
            var graphUploadSamples = new double[60];
            for (var i = 0; i < 60; i++)
            {
                graphDownloadSamples[i] = 118_000 + (i * 7919 % 9) * 900;
                graphUploadSamples[i] = 40_000 + (i * 3571 % 7) * 700;
            }
            graphDownloadSamples[44] = 1_720_000;

            var torrentPreview = normalizedState is "seeding" or "graph" or "after";
            row = new DownloadRow
            {
                Url = torrentPreview
                    ? "magnet:?xt=urn:btih:0123456789abcdef0123456789abcdef01234567&dn=ubuntu-24.04.2-desktop-amd64.iso"
                    : "http://127.0.0.1:8791/big.bin",
                TargetPath = torrentPreview
                    ? Path.Combine(previewDir, "ubuntu-24.04.2-desktop-amd64.iso")
                    : Path.Combine(previewDir, normalizedState + ".bin"),
                StreamType = torrentPreview ? "torrent" : "",
                Connections = 8,
                State = DownloadState.Running
            };
            row.RestoreTiming(DateTime.UtcNow.AddMinutes(-3), null, 180_000);
            if (torrentPreview)
            {
                row.TorrentJobOptionsSnapshotJson = JsonSerializer.Serialize(new TorrentJobOptionsSnapshot
                {
                    SeedGoal = TorrentSeedGoalMode.UntilRatio,
                    SeedRatio = 2.0,
                    SeedTimeMinutes = 60
                });
            }

            if (normalizedState == "queued")
            {
                row.NoteProgress(twoMib, totalBytes);
            }
            else if (normalizedState == "seeding")
            {
                row.NoteProgress(totalBytes, totalBytes);
                row.NoteTorrentSwarm(48_200, 0, 4_404_019, 12, 3);
            }
            else if (normalizedState == "after")
            {
                row.NoteProgress(totalBytes, totalBytes);
                row.NoteTorrentSwarm(48_200, 0, 4_404_019, 12, 3);
            }
            else if (normalizedState == "verifying")
            {
                row.NoteProgress(totalBytes, totalBytes);
                row.NotePhase("Verifying checksum…");
            }
            else if (normalizedState == "finalizing")
            {
                row.NoteProgress(totalBytes, totalBytes);
                row.NotePhase("Merging streams…");
            }
            else if (normalizedState == "graph")
            {
                row.NoteProgress(10L * 1024 * 1024, totalBytes);
                row.NoteTorrentSwarm(44_100, 0, 2_202_009, 12, 3);
            }
            else if (normalizedState == "reconnecting")
            {
                row.NoteProgress(sixMib, totalBytes);
                row.NotePhase("Reconnecting…");
                row.ReconnectAttempt = 2;
                row.ReconnectMaxAttempts = 5;
                row.ReconnectNextRetryUtc = DateTime.UtcNow.AddSeconds(8);
            }
            else
            {
                row.NoteProgress(sixMib, totalBytes);
            }

            if (normalizedState == "downloading")
            {
                var downloaded = sixMib;
                ticker = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(250) };
                ticker.Tick += (_, _) =>
                {
                    downloaded += 46L * 1024;
                    if (downloaded >= fifteenMib)
                    {
                        downloaded = sixMib;
                        row.NoteProgress(0, totalBytes);
                    }
                    row.NoteProgress(downloaded, totalBytes);
                };
                ticker.Start();
            }

            _manager.Rows.Add(row);

            for (var i = 0; i < 200; i++)
            {
                if (_windows.ProgressDialogs.TryGetValue(row, out var candidate)
                    && candidate.IsVisible
                    && candidate.ActualHeight > 0)
                {
                    dialog = candidate;
                    break;
                }
                await Task.Delay(100);
            }

            if (dialog is null)
            {
                throw new TimeoutException("Timed out waiting for progress dialog.");
            }

            if (targetState != DownloadState.Running)
            {
                row.State = targetState;
                if (normalizedState == "queued")
                {
                    _manager.RestoreQueuedRow(row);
                }
                dialog.Refresh();
            }

            if (normalizedState == "graph")
            {
                dialog.SpeedTabRadio.IsChecked = true;
                dialog.Refresh();
                dialog.UpdateLayout();
                dialog.SeedPreviewGraphSamples(graphDownloadSamples, graphUploadSamples);
            }
            if (normalizedState == "after")
            {
                dialog.AfterTabRadio.IsChecked = true;
                dialog.Refresh();
                dialog.UpdateLayout();
            }

            await Task.Delay(3500);
            dialog.Refresh();
            dialog.UpdateLayout();

            var scale = dpi / 96.0;
            var w = (int)Math.Round(dialog.ActualWidth * scale);
            var h = (int)Math.Round(dialog.ActualHeight * scale);
            if (w <= 0 || h <= 0)
            {
                w = Math.Max(1, (int)Math.Round(460 * scale));
                h = Math.Max(1, (int)Math.Round(200 * scale));
            }

            var rtb = new RenderTargetBitmap(w, h, dpi, dpi, PixelFormats.Pbgra32);
            rtb.Render(dialog);

            var pngDir = Path.GetDirectoryName(pngPath);
            if (!string.IsNullOrWhiteSpace(pngDir))
            {
                Directory.CreateDirectory(pngDir);
            }

            using (var fs = File.Create(pngPath))
            {
                var encoder = new PngBitmapEncoder();
                encoder.Frames.Add(BitmapFrame.Create(rtb));
                encoder.Save(fs);
            }

            File.WriteAllText(pngPath + ".done", $"DONE state={normalizedState} dpi={dpi} size={w}x{h}");
        }
        catch (Exception ex)
        {
            try
            {
                var errDir = Path.GetDirectoryName(pngPath);
                if (!string.IsNullOrWhiteSpace(errDir))
                {
                    Directory.CreateDirectory(errDir);
                }
                File.WriteAllText(pngPath + ".done", "ERROR " + ex.Message);
            }
            catch
            {
            }
        }
        finally
        {
            try { ticker?.Stop(); } catch { }
            _settings.ProgressStartView = previousStartView;
            _settings.ProgressDetailsExpanded = previousExpanded;
            if (!hold)
            {
                try
                {
                    if (row is not null)
                    {
                        _manager.Rows.Remove(row);
                    }
                }
                catch { }
                try { dialog?.Close(); } catch { }
                try
                {
                    _ = Dispatcher.BeginInvoke(new Action(() => Application.Current?.Shutdown()));
                }
                catch { }
            }
        }
    }
}
#endif
