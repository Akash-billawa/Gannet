using System.Collections.Generic;
using System.IO;
using System.Reflection;
using System.Runtime.ExceptionServices;
using System.Text.Json.Nodes;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Input;
using System.Windows.Interop;
using System.Windows.Threading;
using Gannet.Core.Engine;
using Gannet.Core.Health;
using Gannet.Core.Journal;
using Gannet.Core.PiecePriority;
using Gannet.Core.Ui;
using Gannet.Shell.ViewModels;
using Gannet.Shell.Views;
using Xunit;

namespace Gannet.Shell.Tests;

// WPF owns one process-wide Application, so this class must never run in
// parallel with the rest of the window tests (or they would be handed a
// shutting-down Application).
[CollectionDefinition("WpfApplication", DisableParallelization = true)]
public sealed class WpfApplicationCollection : ICollectionFixture<WpfApplicationFixture> { }

public sealed class WpfApplicationFixture : IDisposable
{
    private readonly Thread _thread;
    private readonly string _tempProfileRoot;
    private Dispatcher? _dispatcher;

    public WpfApplicationFixture()
    {
        _tempProfileRoot = Path.Combine(Path.GetTempPath(), "gannet-wpf-tests-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(_tempProfileRoot);
        Gannet.Core.Engine.ProfileRoot.OverrideProductionRootForTests(_tempProfileRoot);

        using var ready = new ManualResetEventSlim();
        Exception? startupFailure = null;

        _thread = new Thread(() =>
        {
            try
            {
                var dispatcher = Dispatcher.CurrentDispatcher;
                SynchronizationContext.SetSynchronizationContext(
                    new DispatcherSynchronizationContext(dispatcher));

                var app = new Application { ShutdownMode = ShutdownMode.OnExplicitShutdown };
                app.Resources["BoolToVisibilityConverter"] = new BooleanToVisibilityConverter(); // MainWindow.xaml uses {StaticResource BoolToVisibilityConverter} from App.xaml
                app.Resources.MergedDictionaries.Add(new ResourceDictionary
                {
                    Source = new Uri("pack://application:,,,/Gannet.Shell;component/Themes/Obsidian.xaml", UriKind.Absolute)
                });
                ThemeManager.Apply("dark");
                Strings.Initialize("en");

                _dispatcher = dispatcher;
                ready.Set();
                Dispatcher.Run();
            }
            catch (Exception ex)
            {
                startupFailure = ex;
                ready.Set();
            }
        })
        {
            IsBackground = true,
            Name = "WpfApplicationFixture"
        };
        _thread.SetApartmentState(ApartmentState.STA);
        _thread.Start();
        ready.Wait();

        if (startupFailure is not null)
            ExceptionDispatchInfo.Capture(startupFailure).Throw();
    }

    public void Run(Func<Task> action, TimeSpan? timeout = null)
    {
        var dispatcher = _dispatcher
            ?? throw new InvalidOperationException("WPF dispatcher is not initialized.");

        using var done = new ManualResetEventSlim();
        Exception? failure = null;

        dispatcher.InvokeAsync(async () =>
        {
            try
            {
                await action();
            }
            catch (Exception ex)
            {
                failure = ex;
            }
            finally
            {
                try
                {
                    done.Set();
                }
                catch (ObjectDisposedException)
                {
                }
            }
        });

        if (!done.Wait(timeout ?? TimeSpan.FromSeconds(60)))
            throw new TimeoutException("STA test timed out");

        if (failure is not null)
            ExceptionDispatchInfo.Capture(failure).Throw();
    }

    public void Dispose()
    {
        _dispatcher?.InvokeShutdown();
        _thread.Join(TimeSpan.FromSeconds(10));
        Gannet.Core.Engine.ProfileRoot.ResetForTesting();
        try
        {
            if (Directory.Exists(_tempProfileRoot))
                Directory.Delete(_tempProfileRoot, recursive: true);
        }
        catch
        {
            // Best-effort cleanup for temp profile directory.
        }
    }
}

internal sealed class LiveSwarmFactAttribute : FactAttribute
{
    public LiveSwarmFactAttribute()
    {
        if (Environment.GetEnvironmentVariable("GANNET_LIVE_SWARM") != "1")
        {
            Skip = "Live public-swarm UI test is opt-in; set GANNET_LIVE_SWARM=1 (aria2c from publish_out or an installed app).";
            return;
        }

        if (!File.Exists(DownloadManager.ResolveAria2cPath()))
            Skip = "aria2c not found at " + DownloadManager.ResolveAria2cPath() + ".";
    }
}

// Interactive WPF check for the torrent page. One STA application/thread runs
// every step because WPF allows only one Application per AppDomain; the test
// drives the shipping windows and their real routed/click paths rather than
// re-implementing the presentation in a fake.
[Collection("WpfApplication")]
public sealed class TorrentPageInteractiveTests
{
    private const string SintelMagnet = "magnet:?xt=urn:btih:08ada5a7a6183aae1e09d831df6748d566095a10&dn=Sintel&tr=udp%3A%2F%2Ftracker.opentrackr.org%3A1337&tr=udp%3A%2F%2Fexplodie.org%3A6969&tr=udp%3A%2F%2Ftracker.openbittorrent.com%3A6969";
    private readonly WpfApplicationFixture _wpf;

    public TorrentPageInteractiveTests(WpfApplicationFixture wpf)
    {
        _wpf = wpf;
    }

    [Fact]
    public void TorrentPage_WindowsMenusAndModeCopy_WorkEndToEnd()
    {
        _wpf.Run(async () =>
        {
            var settings = AppSettings.Load();
            // ---- 9: the public-tracker opt-out is a real, checked control ---
            var settingsDialog = new SettingsDialog(AppSettings.Load());
            Assert.True(settingsDialog.AutoAddPublicTrackersCheck.IsChecked);
            settingsDialog.AutoAddPublicTrackersCheck.IsChecked = false;
            Assert.False(settingsDialog.AutoAddPublicTrackersCheck.IsChecked);

            var window = new MainWindow();
            Application.Current!.MainWindow = window;

            // ---- 6: modeless tabbed details window -------------------------
            var row = NewTorrentRow();
            row.TargetPath = @"C:\Downloads\Interactive.Fixture.1080p";
            row.NoteProgress(512, 1024);
            row.State = DownloadState.Running;
            row.SetTorrentSeeding();
            row.NoteTorrentSwarm(1_572_864, 0, 512, 12, 48);
            row.TorrentAllFiles = new List<PersistedTorrentFile>
            {
                new() { Index = 1, Path = "Interactive.Fixture.1080p/video.mkv", Length = 1024 }
            };

            var details = new TorrentDetailsWindow(row, settings.Torrents);
            details.Show();
            await PumpUntil(() => details.DetailsTabs.Items.Count == 4
                && details.StatusValue.Text.Length > 0, "details window did not render");
            Assert.Equal(4, details.DetailsTabs.Items.Count);
            Assert.Equal(row.StateLabel, details.StatusValue.Text);
            Assert.Contains("1.5 MB/s", details.TelemetryValue.Text);
            Assert.Equal(Visibility.Visible, details.PrivateBadge.Visibility);
            Assert.Contains("infoHash:", details.InfoHashText.Text);
            // Live refresh is tab-scoped: the file list is only read once its tab
            // is the visible one, so it stays empty while Overview is showing.
            Assert.Empty(details.FilesGrid.Items);

            // Selecting a tab refreshes that tab without pressing Refresh.
            details.DetailsTabs.SelectedIndex = 1;
            await PumpUntil(() => details.FilesGrid.Items.Count == 1,
                "selecting the Files tab did not live-refresh it");

            // Real click on Refresh while the window is live (manual escape hatch).
            details.RefreshButton.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
            await Task.Delay(200);
            Assert.Equal(4, details.DetailsTabs.Items.Count);

            // ---- 2/7/13: menu composition on the real MainWindow -----------
            var manager = (DownloadManager)(GetField(window, "_manager")
                ?? throw new InvalidOperationException("main window has no manager"));
            manager.Rows.Add(row);
            window.Downloads.SelectedItem = row;
            var completedMenu = BuildRowMenu(window, row);
            var completedHeaders = completedMenu.Items.OfType<MenuItem>()
                .Select(item => item.Header?.ToString()).ToList();
            Assert.Contains(Strings.Get("copy-torrent-info"), completedHeaders);
            Assert.Contains(Strings.Get("torrent-details") + "…", completedHeaders);
            Assert.DoesNotContain(Strings.Get("copy-download-url"), completedHeaders);
            Assert.DoesNotContain(Strings.Get("refresh-download-address"), completedHeaders);
            Assert.DoesNotContain(Strings.Get("connections") + "…", completedHeaders);

            // A live torrent has the same torrent facts and no HTTP actions.
            row.State = DownloadState.Running;
            var liveMenu = BuildRowMenu(window, row);
            var liveHeaders = liveMenu.Items.OfType<MenuItem>()
                .Select(item => item.Header?.ToString()).ToList();
            Assert.Contains(Strings.Get("copy-torrent-info"), liveHeaders);
            Assert.DoesNotContain(Strings.Get("refresh-download-address"), liveHeaders);
            Assert.DoesNotContain(Strings.Get("connections") + "…", liveHeaders);

            // An HTTP row keeps the HTTP actions and has no torrent entries.
            var http = new DownloadRow
            {
                Url = "https://example.test/file.bin",
                TargetPath = @"C:\Downloads\file.bin",
                State = DownloadState.Running
            };
            var httpMenu = BuildRowMenu(window, http);
            var httpHeaders = httpMenu.Items.OfType<MenuItem>()
                .Select(item => item.Header?.ToString()).ToList();
            Assert.Contains(Strings.Get("copy-referrer-url"), httpHeaders);
            Assert.Contains(Strings.Get("refresh-download-address"), httpHeaders);
            Assert.Contains(Strings.Get("connections") + "…", httpHeaders);
            Assert.DoesNotContain(Strings.Get("copy-torrent-info"), httpHeaders);

            // ---- 10: swarm card fed by row telemetry ------------------------
            SetField(window, "_uiMode", DownloadUiMode.Torrent);
            Invoke(window, "UpdateSwarmCard");
            Assert.Equal(Visibility.Visible, window.SwarmCardRows.Visibility);
            Assert.Contains("1.5 MB/s", window.SwarmSpeedText.Text);
            Assert.Equal(settings.Torrents.ListenPortSummary(), window.SwarmPortText.Text);

            // ---- 12: mode-aware header wording ------------------------------
            SetField(window, "_categoryFilter", "All");
            Assert.Equal(Strings.Get("all-torrents"),
                Invoke(window, "CurrentNavLabel") as string);

            settingsDialog.Close();
            window.Close();
            details.Close();
        });
    }

    [Fact]
    public void TorrentRowSurfaces_AreWiredInTheShippingXaml()
    {
        var main = File.ReadAllText(ShellSourcePath("MainWindow.xaml"));
        Assert.Contains("TorrentTelemetryText", main);
        Assert.Contains("ShowPrivateBadge", main);
        Assert.Contains("Tag=\"Seeding\"", main);
        Assert.Contains("MouseLeftButtonDown=\"OnHealthBadgeClick\"", main);
        Assert.Contains("MouseLeftButtonDown=\"OnPieceBadgeClick\"", main);
        Assert.DoesNotContain("loc.health-badge-tooltip", main);
        Assert.Contains("loc.piece-badge-tooltip", main);

        var magnet = File.ReadAllText(ShellSourcePath("FileInfoDialog.xaml"));
        Assert.Contains("MagnetPublicTrackerNote", magnet);
        Assert.Contains("magnet-public-tracker-disclosure", File.ReadAllText(ShellSourcePath("FileInfoDialog.xaml.cs")));

        var settings = File.ReadAllText(ShellSourcePath("SettingsDialog.xaml"));
        Assert.Contains("AutoAddPublicTrackersCheck", settings);
    }

    [Fact]
    public void TorrentPage_BadgeClicks_OpenHealthAndPiecePanels()
    {
        _wpf.Run(async () =>
        {
            var window = new MainWindow();
            new WindowInteropHelper(window).EnsureHandle();

            var row = new DownloadRow
            {
                StreamType = "torrent",
                Url = "magnet:?xt=urn:btih:" + new string('c', 40),
                TorrentInfoHash = new string('c', 40),
                Aria2Gid = "interactive-gid",
                Category = "Video",
                TargetPath = Path.Combine(Path.GetTempPath(), "interactive-torrent-" + Guid.NewGuid().ToString("N")),
                State = DownloadState.Running,
                HealthBadgeText = "88 good",
                PieceModeBadgeText = "RarestFirst"
            };

            var manager = (DownloadManager)(GetField(window, "_manager")
                ?? throw new InvalidOperationException("main window has no manager"));
            manager.Rows.Add(row);
            window.Downloads.SelectedItem = row;

            var presenter = new ContentPresenter
            {
                Content = row,
                ContentTemplate = window.Downloads.ItemTemplate
            };
            presenter.Measure(new Size(400, 400));
            presenter.Arrange(new Rect(0, 0, 400, 400));
            presenter.UpdateLayout();

            var healthBadge = window.Downloads.ItemTemplate.FindName("HealthBadge", presenter) as TextBlock;
            Assert.NotNull(healthBadge);
            RaiseLeftClick(healthBadge!);

            var healthPanel = Application.Current!.Windows.OfType<HealthPanel>().Single();
            Assert.Equal(row, window.Downloads.SelectedItem);
            healthPanel.RefreshPieceButton.RaiseEvent(new RoutedEventArgs(ButtonBase.ClickEvent));
            await PumpUntil(() => healthPanel.PieceText.Text.Contains("No live torrent engine", StringComparison.OrdinalIgnoreCase),
                "HealthPanel PieceText did not report missing engine");
            healthPanel.MasterToggleButton.RaiseEvent(new RoutedEventArgs(ButtonBase.ClickEvent));
            healthPanel.Close();

            var pieceBadge = window.Downloads.ItemTemplate.FindName("PieceModeBadge", presenter) as TextBlock;
            Assert.NotNull(pieceBadge);
            RaiseLeftClick(pieceBadge!);

            var piecePanel = Application.Current!.Windows.OfType<PiecePanel>().Single();
            Assert.Equal(row, window.Downloads.SelectedItem);
            Assert.Equal(3, piecePanel.ModeCombo.Items.Count);
            piecePanel.ModeCombo.SelectedIndex = 2;
            Assert.Equal(Visibility.Visible, piecePanel.SequentialApproxNote.Visibility);
            Assert.Contains("approximation", piecePanel.SequentialApproxNote.Text, StringComparison.OrdinalIgnoreCase);
            piecePanel.RefreshPreviewButton.RaiseEvent(new RoutedEventArgs(ButtonBase.ClickEvent));
            Assert.Contains("estimate", piecePanel.PreviewReadyText.Text, StringComparison.OrdinalIgnoreCase);
            piecePanel.Close();

            SetField(window, "_bypassExitPrompt", true);
            window.Close();
            Assert.Empty(Application.Current!.Windows.OfType<HealthPanel>());
            Assert.Empty(Application.Current!.Windows.OfType<PiecePanel>());
        });
    }

    [Fact]
    public void PiecePanel_RealHost_ClickThroughPersists()
    {
        _wpf.Run(async () =>
        {
            var dir = Path.Combine(Path.GetTempPath(), "piece-panel-interactive-" + Guid.NewGuid().ToString("N"));
            Directory.CreateDirectory(dir);
            try
            {
                using var journal = new TorrentJournal(Path.Combine(dir, "journal.db"));
                using var host = new PiecePriorityHost(dir, journal);
                var vm = new PiecePanelViewModel();
                var panel = new PiecePanel(vm, host, "gid-piece");
                try
                {
                    panel.Show();
                    await PumpUntil(() => panel.IsLoaded, "PiecePanel did not load");

                    panel.ModeCombo.SelectedIndex = 1;
                    Assert.Equal(PieceMode.HeadTail, vm.Mode);

                    panel.PreviewToggle.IsChecked = true;
                    Assert.True(host.Service.IsEngaged("gid-piece"));
                    panel.PreviewToggle.IsChecked = false;
                    Assert.False(host.Service.IsEngaged("gid-piece"));

                    panel.HeadPercentBox.Text = "10";
                    panel.TailPercentBox.Text = "8";
                    Assert.Equal(10.0, host.Config.HeadPercent, 4);
                    Assert.Equal(8.0, host.Config.TailPercent, 4);

                    panel.HeadPercentBox.Text = "40";
                    Assert.False(string.IsNullOrWhiteSpace(panel.ValidationText.Text));
                    Assert.Equal(10.0, host.Config.HeadPercent, 4);

                    panel.HeadPercentBox.Text = "10";
                    Assert.Equal(string.Empty, panel.ValidationText.Text);

                    panel.RefreshPreviewButton.RaiseEvent(new RoutedEventArgs(ButtonBase.ClickEvent));
                    Assert.Contains("estimate", panel.PreviewReadyText.Text, StringComparison.OrdinalIgnoreCase);
                }
                finally
                {
                    panel.Close();
                }
            }
            finally
            {
                try
                {
                    if (Directory.Exists(dir)) Directory.Delete(dir, recursive: true);
                }
                catch
                {
                    // Best-effort cleanup for SQLite pool handles on Windows.
                }
            }
        });
    }

    [LiveSwarmFact]
    [Trait("Category", "LiveSwarm")]
    public void LiveSintelMagnet_HealthAndPiecePanels_UseRealSwarmAndClickThrough()
    {
        _wpf.Run(async () =>
        {
            var dir = Path.Combine(Path.GetTempPath(), "gannet-live-ui-" + Guid.NewGuid().ToString("N"));
            Directory.CreateDirectory(dir);
            var downloadDir = Path.Combine(dir, "download");
            Directory.CreateDirectory(downloadDir);
            Aria2Engine? engine = null;
            string? magnetGid = null;
            string? gid = null;
            try
            {
                using var journal = new TorrentJournal(Path.Combine(dir, "journal.db"));
                using var healthHost = new HealthHost(dir, journal);

                engine = await SharedAria2Engine.GetAsync(Aria2EngineRole.Torrent);
                magnetGid = await engine.AddUriAsync(new[] { SintelMagnet }, new Dictionary<string, string>
                {
                    ["dir"] = downloadDir,
                    ["bt-save-metadata"] = "false",
                    ["max-download-limit"] = "50K"
                });

                long totalLength = 0;
                var numPieces = 0;
                var numPeers = 0;
                var connections = 0;
                string? lastActive = null;
                var deadline = DateTime.UtcNow.AddMinutes(3);
                while (DateTime.UtcNow < deadline)
                {
                    var active = await engine.RpcAsync("aria2.tellActive",
                        new object?[] { new[] { "gid", "status", "totalLength", "numPieces", "connections", "numPeers" } });
                    lastActive = active?.ToJsonString();
                    var items = active?.AsArray();
                    if (items is not null)
                    {
                        foreach (var item in items)
                        {
                            var candidate = item?["gid"]?.ToString();
                            if (string.IsNullOrEmpty(candidate)
                                || string.Equals(candidate, magnetGid, StringComparison.Ordinal))
                                continue;

                            var candidateLength = ReadStatusLong(item, "totalLength");
                            var candidateConnections = ReadStatusInt(item, "connections");
                            if (candidateLength <= 0 || candidateConnections <= 0) continue;

                            gid = candidate;
                            totalLength = candidateLength;
                            numPieces = ReadStatusInt(item, "numPieces");
                            numPeers = ReadStatusInt(item, "numPeers");
                            connections = candidateConnections;
                            break;
                        }
                    }

                    if (!string.IsNullOrEmpty(gid)) break;
                    await Task.Delay(500);
                }

                if (string.IsNullOrEmpty(gid))
                {
                    Assert.Fail("Timed out waiting for the Sintel content GID in aria2.tellActive: magnetGid=" + (magnetGid ?? "<null>") + ", lastActive=" + (lastActive ?? "<null>"));
                }
                var contentGid = gid!;

                PieceAvailabilityResult? availability = null;
                for (var i = 0; i < 30; i++)
                {
                    availability = await healthHost.ReadPieceAvailabilityAsync(contentGid);
                    if (availability is { ReadError: null }
                        && availability.ObservedPeers > 0
                        && availability.TotalPieces > 0
                        && availability.PiecesWithAnyCopy > 0)
                    {
                        break;
                    }

                    await Task.Delay(1000);
                }

                Assert.NotNull(availability);
                Assert.Null(availability!.ReadError);
                Assert.True(availability.ObservedPeers > 0,
                    $"Expected ObservedPeers > 0 (got {availability.ObservedPeers}, connections={connections}, numPeers={numPeers}).");
                Assert.True(availability.TotalPieces > 0,
                    $"Expected TotalPieces > 0 (got {availability.TotalPieces}, numPieces={numPieces}, totalLength={totalLength}).");
                Assert.True(availability.PiecesWithAnyCopy > 0,
                    $"Expected PiecesWithAnyCopy > 0 (got {availability.PiecesWithAnyCopy}, ObservedPeers={availability.ObservedPeers}).");

                var healthVm = new HealthPanelViewModel();
                var healthPanel = new HealthPanel(healthVm, healthHost, () => contentGid);
                try
                {
                    healthPanel.Show();
                    await PumpUntil(() => healthPanel.IsLoaded, "HealthPanel did not load");
                    var before = healthPanel.PieceText.Text;
                    for (var attempt = 0; attempt < 5; attempt++)
                    {
                        healthPanel.RefreshPieceButton.RaiseEvent(new RoutedEventArgs(ButtonBase.ClickEvent));
                        await PumpUntil(
                            () => healthPanel.RefreshPieceButton.IsEnabled
                                && !string.Equals(healthPanel.PieceText.Text, before, StringComparison.Ordinal),
                            "HealthPanel refresh did not finish",
                            400);
                        if (healthPanel.PieceText.Text.Contains("pieces with at least one copy", StringComparison.OrdinalIgnoreCase))
                            break;
                        await Task.Delay(1000);
                    }

                    Assert.Contains("pieces with at least one copy", healthPanel.PieceText.Text, StringComparison.OrdinalIgnoreCase);
                    Assert.DoesNotContain("No live torrent engine", healthPanel.PieceText.Text, StringComparison.OrdinalIgnoreCase);
                    Assert.DoesNotContain("No connected peers", healthPanel.PieceText.Text, StringComparison.OrdinalIgnoreCase);
                    CapturePanelIfRequested(healthPanel, "health-live");
                    await HoldPanelIfRequested();
                    healthPanel.MasterToggleButton.RaiseEvent(new RoutedEventArgs(ButtonBase.ClickEvent)); // real toggle path
                }
                finally
                {
                    healthPanel.Close();
                }

                using var pieceHost = new PiecePriorityHost(dir, journal)
                {
                    TorrentInfoProvider = _ => (totalLength, false)
                };
                PieceApplyResult? published = null;
                pieceHost.ApplyPublished += (_, result) => published = result;
                var pieceVm = new PiecePanelViewModel();
                var piecePanel = new PiecePanel(pieceVm, pieceHost, contentGid);
                try
                {
                    piecePanel.Show();
                    await PumpUntil(() => piecePanel.IsLoaded, "PiecePanel did not load");
                    piecePanel.ModeCombo.SelectedIndex = 2; // HeadTail approximation
                    Assert.NotNull(published);
                    Assert.Equal(contentGid, published!.TorrentId);
                    Assert.Equal(PieceMode.HeadTail, published.Mode);
                    Assert.True(published.SequentialApproximation);
                    piecePanel.PreviewToggle.IsChecked = true;
                    Assert.True(pieceHost.Service.IsEngaged(contentGid));
                    piecePanel.HeadPercentBox.Text = "12";
                    piecePanel.TailPercentBox.Text = "9";
                    Assert.Equal(12.0, pieceHost.Config.HeadPercent, 4);
                    Assert.Equal(9.0, pieceHost.Config.TailPercent, 4);
                    Assert.Equal(string.Empty, piecePanel.ValidationText.Text);
                    piecePanel.RefreshPreviewButton.RaiseEvent(new RoutedEventArgs(ButtonBase.ClickEvent));
                    Assert.Contains("estimate", piecePanel.PreviewReadyText.Text, StringComparison.OrdinalIgnoreCase);
                    CapturePanelIfRequested(piecePanel, "piece-live");
                    await HoldPanelIfRequested();
                    piecePanel.PreviewToggle.IsChecked = false;
                    Assert.False(pieceHost.Service.IsEngaged(contentGid));
                }
                finally
                {
                    piecePanel.Close();
                }
            }
            finally
            {
                if (engine is not null && !string.IsNullOrEmpty(gid))
                {
                    try { await engine.ForceRemoveAsync(gid); } catch { }
                }

                SharedAria2Engine.Shutdown();

                try
                {
                    Microsoft.Data.Sqlite.SqliteConnection.ClearAllPools();
                    if (Directory.Exists(dir)) Directory.Delete(dir, recursive: true);
                }
                catch
                {
                    // Best-effort cleanup for SQLite pool handles on Windows.
                }
            }
        }, TimeSpan.FromMinutes(5));
    }

    private static string ShellSourcePath(string relative) => Path.GetFullPath(
        Path.Combine(AppContext.BaseDirectory, "..", "..", "..", "..", "Gannet.Shell", relative));

    private static void RaiseLeftClick(UIElement target)
    {
        var e = new MouseButtonEventArgs(Mouse.PrimaryDevice, Environment.TickCount, MouseButton.Left)
        {
            RoutedEvent = UIElement.MouseLeftButtonDownEvent
        };
        target.RaiseEvent(e);
        Assert.True(e.Handled);
    }

    private static DownloadRow NewTorrentRow() => new()
    {
        StreamType = "torrent",
        Url = "magnet:?xt=urn:btih:" + new string('b', 40) + "&dn=Interactive.Fixture",
        TorrentInfoHash = new string('b', 40),
        Category = "Video",
        TorrentIsPrivate = true
    };

    private static ContextMenu BuildRowMenu(MainWindow window, DownloadRow row)
    {
        Invoke(window, "BuildRowMenu", row);
        return window.RowMenu;
    }

    private static object? Invoke(object target, string method, params object?[] args)
    {
        var info = target.GetType().GetMethod(method,
            BindingFlags.Instance | BindingFlags.NonPublic | BindingFlags.Public)
            ?? throw new InvalidOperationException("missing method " + method);
        return info.Invoke(target, args);
    }

    private static object? GetField(object target, string name)
        => target.GetType().GetField(name,
            BindingFlags.Instance | BindingFlags.NonPublic | BindingFlags.Public)
            ?.GetValue(target);

    private static void SetField(object target, string name, object? value)
    {
        var field = target.GetType().GetField(name,
            BindingFlags.Instance | BindingFlags.NonPublic | BindingFlags.Public)
            ?? throw new InvalidOperationException("missing field " + name);
        field.SetValue(target, value);
    }

    private static int ReadStatusInt(JsonNode? status, string key) =>
        int.TryParse(status?[key]?.ToString(), out var value) ? value : 0;

    private static long ReadStatusLong(JsonNode? status, string key) =>
        long.TryParse(status?[key]?.ToString(), out var value) ? value : 0;

    private static async Task PumpUntil(Func<bool> condition, string message, int iterations = 100)
    {
        for (var i = 0; i < iterations && !condition(); i++)
            await Task.Delay(20);
        Assert.True(condition(), message);
    }

    private static void CapturePanelIfRequested(Window panel, string name)
    {
        var dir = Environment.GetEnvironmentVariable("GANNET_LIVE_UI_CAPTURE_DIR");
        if (string.IsNullOrWhiteSpace(dir)) return;
        Directory.CreateDirectory(dir);
        panel.UpdateLayout();
        var width = (int)Math.Ceiling(panel.ActualWidth);
        var height = (int)Math.Ceiling(panel.ActualHeight);
        if (width <= 0 || height <= 0) return;
        var bitmap = new System.Windows.Media.Imaging.RenderTargetBitmap(width, height, 96, 96, System.Windows.Media.PixelFormats.Pbgra32);
        bitmap.Render(panel);
        var encoder = new System.Windows.Media.Imaging.PngBitmapEncoder();
        encoder.Frames.Add(System.Windows.Media.Imaging.BitmapFrame.Create(bitmap));
        using var stream = File.Create(Path.Combine(dir, name + "-" + DateTime.Now.ToString("HHmmssfff", System.Globalization.CultureInfo.InvariantCulture) + ".png"));
        encoder.Save(stream);
    }

    private static async Task HoldPanelIfRequested()
    {
        if (!int.TryParse(Environment.GetEnvironmentVariable("GANNET_LIVE_UI_HOLD_MS"), out var ms) || ms <= 0) return;
        await Task.Delay(Math.Min(ms, 15000));
    }
}
