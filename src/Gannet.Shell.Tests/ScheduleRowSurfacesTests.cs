using System.IO;
using System.Net;
using System.Net.Sockets;
using System.Reflection;
using System.Text;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Threading;
using Gannet.Core.Queues;
using Xunit;

namespace Gannet.Shell.Tests;

public sealed class ScheduleRowSurfaceContractTests
{
    private static DirectoryInfo FindRepoRoot()
    {
        for (var d = new DirectoryInfo(AppContext.BaseDirectory); d is not null; d = d.Parent)
        {
            if (File.Exists(Path.Combine(d.FullName, "Gannet.sln")))
                return d;
        }
        throw new DirectoryNotFoundException("Could not find repository root containing Gannet.sln.");
    }

    private static string ReadRepoFile(params string[] parts)
    {
        var root = FindRepoRoot();
        var path = Path.Combine(new[] { root.FullName }.Concat(parts).ToArray());
        if (!File.Exists(path))
            throw new FileNotFoundException("repo file not found: " + string.Join("/", parts));
        return File.ReadAllText(path, Encoding.UTF8);
    }

    private static int CountOccurrences(string text, string token)
    {
        var count = 0;
        var index = 0;
        while ((index = text.IndexOf(token, index, StringComparison.Ordinal)) >= 0)
        {
            count++;
            index += token.Length;
        }
        return count;
    }

    [Fact]
    public void RowTemplate_HasScheduledBadge()
    {
        var xaml = ReadRepoFile("src", "Gannet.Shell", "MainWindow.xaml");
        Assert.Contains("AutomationProperties.AutomationId=\"ScheduledBadge\"", xaml, StringComparison.Ordinal);
        Assert.Contains("{Binding ScheduledBadgeText, Mode=OneWay}", xaml, StringComparison.Ordinal);
        Assert.Contains("{Binding ShowScheduledBadge", xaml, StringComparison.Ordinal);
        Assert.Contains("&#x23F0;", xaml, StringComparison.Ordinal);
    }

    [Fact]
    public void RowMenu_And_Handlers_SourceContract()
    {
        var cs = ReadRepoFile("src", "Gannet.Shell", "MainWindow.xaml.cs");
        Assert.Contains("\"RowMenu_StartNow\"", cs, StringComparison.Ordinal);
        Assert.Contains("\"RowMenu_ChangeSchedule\"", cs, StringComparison.Ordinal);
        Assert.Contains("\"RowMenu_RemoveSchedule\"", cs, StringComparison.Ordinal);
        Assert.Contains("StartScheduledRowNow", cs, StringComparison.Ordinal);
        Assert.Contains("ChangeRowSchedule", cs, StringComparison.Ordinal);
        Assert.Contains("RemoveRowSchedule", cs, StringComparison.Ordinal);
        Assert.Contains("new RescheduleDialog(row, current) { Owner = this }", cs, StringComparison.Ordinal);
        Assert.Contains("_manager.ChangeSchedule(row, next)", cs, StringComparison.Ordinal);
        Assert.Contains("_manager.RemoveSchedule(row)", cs, StringComparison.Ordinal);
        Assert.Contains("if (row.ScheduledStartUtc is not null && row.State == DownloadState.Queued)", cs, StringComparison.Ordinal);
    }

    [Fact]
    public void ExpiredLinkToast_OffersRefreshAction()
    {
        var cs = ReadRepoFile("src", "Gannet.Shell", "MainWindow.xaml.cs");
        var start = cs.IndexOf("private void OnGroupedErrors(", StringComparison.Ordinal);
        Assert.True(start >= 0, "OnGroupedErrors not found.");
        var end = cs.IndexOf("private void ShowRowInMainWindow(", start, StringComparison.Ordinal);
        Assert.True(end > start, "ShowRowInMainWindow not found after OnGroupedErrors.");
        var singleEnd = cs.IndexOf("var message = GroupedNoticeBuffer.FormatErrorNotice(", start, StringComparison.Ordinal);
        Assert.True(singleEnd > start && singleEnd < end, "Grouped notice branch not found inside OnGroupedErrors.");

        var singleRowRegion = cs[start..singleEnd];
        Assert.Contains("DownloadProgressDialog.IsExpiredLink(row)", singleRowRegion, StringComparison.Ordinal);
        Assert.Contains("Strings.Get(\"progress-refresh-link\")", singleRowRegion, StringComparison.Ordinal);
        Assert.Contains("() => RefreshAddressForRow(row)", singleRowRegion, StringComparison.Ordinal);
        Assert.Equal(1, CountOccurrences(singleRowRegion, "ShowToast("));
    }

    [Fact]
    public void SchedulerDialog_RowScheduleEta_SourceContract()
    {
        var cs = ReadRepoFile("src", "Gannet.Shell", "SchedulerDialog.xaml.cs");
        Assert.Contains("return ScheduleTimeFormat.StartsText(rowScheduled);", cs, StringComparison.Ordinal);
        Assert.Contains("queueRows.Any(r => r.ScheduledStartUtc is not null)", cs, StringComparison.Ordinal);
    }

    [Fact]
    public void PropertiesDialog_ScheduledStart_SourceContract()
    {
        var xaml = ReadRepoFile("src", "Gannet.Shell", "PropertiesDialog.xaml");
        var cs = ReadRepoFile("src", "Gannet.Shell", "PropertiesDialog.xaml.cs");
        Assert.Contains("x:Name=\"ScheduledStartText\"", xaml, StringComparison.Ordinal);
        Assert.Contains("ScheduleTimeFormat.StartsText(scheduledStart)", cs, StringComparison.Ordinal);
    }

    [Fact]
    public void BuildNumber_IsTwelve_Everywhere()
    {
        var projects = new[]
        {
            new[] { "src", "Gannet.Shell", "Gannet.Shell.csproj" },
            new[] { "src", "Gannet.CrashReporter", "Gannet.CrashReporter.csproj" },
            new[] { "src", "Gannet.Installer", "Gannet.Installer.csproj" }
        };

        foreach (var parts in projects)
        {
            var text = ReadRepoFile(parts);
            Assert.Contains("<BuildNumber>12</BuildNumber>", text, StringComparison.Ordinal);
            Assert.DoesNotContain("<BuildNumber>11</BuildNumber>", text, StringComparison.Ordinal);
        }
    }

    [Fact]
    public void Changelog_And_Docs()
    {
        var changelog = ReadRepoFile("CHANGELOG.md");
        Assert.Contains("Schedule a download from the New download dialog.", changelog, StringComparison.Ordinal);

        var doc = ReadRepoFile("docs", "22-scheduled-download-start.md");
        Assert.Contains("ScheduledStartUtc", doc, StringComparison.Ordinal);
        Assert.Contains("ResolveLocal", doc, StringComparison.Ordinal);
    }
}

[Collection("WpfApplication")]
public sealed class ScheduleRowMenuTests
{
    private readonly WpfApplicationFixture _wpf;

    public ScheduleRowMenuTests(WpfApplicationFixture wpf)
    {
        _wpf = wpf;
    }

    private static MenuItem FindMenuItemByAutomationId(ContextMenu menu, string automationId)
    {
        foreach (var entry in menu.Items)
        {
            if (entry is MenuItem item
                && string.Equals(AutomationProperties.GetAutomationId(item), automationId, StringComparison.Ordinal))
            {
                return item;
            }
        }
        throw new InvalidOperationException($"Menu item with AutomationId '{automationId}' was not found.");
    }

    [Fact]
    public void BuildRowMenu_ScheduledRow_AddsScheduleActionsFirst()
    {
        _wpf.Run(() =>
        {
            if (!Strings.IsReady) Strings.Initialize("en");
            using var harness = new Harness();
            var row = harness.AddQueuedRow("http://127.0.0.1:9/scheduled.bin");
            var utc = DateTime.SpecifyKind(DateTime.UtcNow.AddHours(3), DateTimeKind.Utc);
            harness.Manager.ScheduleRow(row, utc);

            harness.BuildMenu(row);

            Assert.True(harness.RowMenu.Items.Count > 4);
            var item0 = Assert.IsType<MenuItem>(harness.RowMenu.Items[0]);
            var item1 = Assert.IsType<MenuItem>(harness.RowMenu.Items[1]);
            var item2 = Assert.IsType<MenuItem>(harness.RowMenu.Items[2]);
            Assert.IsType<Separator>(harness.RowMenu.Items[3]);
            Assert.IsType<MenuItem>(harness.RowMenu.Items[4]);

            Assert.Equal(Strings.Get("start-now"), item0.Header);
            Assert.Equal("RowMenu_StartNow", AutomationProperties.GetAutomationId(item0));

            Assert.Equal(Strings.Get("schedule-change"), item1.Header);
            Assert.Equal("RowMenu_ChangeSchedule", AutomationProperties.GetAutomationId(item1));

            Assert.Equal(Strings.Get("schedule-remove"), item2.Header);
            Assert.Equal("RowMenu_RemoveSchedule", AutomationProperties.GetAutomationId(item2));
            return Task.CompletedTask;
        });
    }

    [Fact]
    public void BuildRowMenu_UnscheduledQueuedRow_HasNoScheduleActions()
    {
        _wpf.Run(() =>
        {
            if (!Strings.IsReady) Strings.Initialize("en");
            using var harness = new Harness();
            var row = harness.AddQueuedRow("http://127.0.0.1:9/plain.bin");

            harness.BuildMenu(row);

            var scheduleHeaders = new HashSet<string>(StringComparer.Ordinal)
            {
                Strings.Get("start-now"),
                Strings.Get("schedule-change"),
                Strings.Get("schedule-remove")
            };

            foreach (var entry in harness.RowMenu.Items)
            {
                if (entry is MenuItem menuItem && menuItem.Header is string header)
                    Assert.DoesNotContain(header, scheduleHeaders);
            }

            var first = Assert.IsType<MenuItem>(harness.RowMenu.Items[0]);
            Assert.Equal(Strings.Get("refresh-download-address"), first.Header);
            return Task.CompletedTask;
        });
    }

    [Fact]
    public void RemoveScheduleMenuItem_ClearsScheduleOnly()
    {
        _wpf.Run(() =>
        {
            if (!Strings.IsReady) Strings.Initialize("en");
            using var harness = new Harness();
            var row = harness.AddQueuedRow("http://127.0.0.1:9/remove.bin");
            harness.Manager.ScheduleRow(row, DateTime.SpecifyKind(DateTime.UtcNow.AddHours(3), DateTimeKind.Utc));

            harness.BuildMenu(row);
            var removeItem = FindMenuItemByAutomationId(harness.RowMenu, "RowMenu_RemoveSchedule");
            removeItem.RaiseEvent(new RoutedEventArgs(MenuItem.ClickEvent));

            Assert.Null(row.ScheduledStartUtc);
            Assert.Null(harness.Manager.NextScheduledStartUtc());
            Assert.Equal(DownloadState.Queued, row.State);
            Assert.True(row.IsDeferred);
            return Task.CompletedTask;
        });
    }

    [Fact]
    public void StartNowMenuItem_StartsScheduledRow()
    {
        _wpf.Run(() =>
        {
            if (!Strings.IsReady) Strings.Initialize("en");
            using var server = new BlackholeServer();
            using var harness = new Harness();
            var row = harness.AddQueuedRow(server.Url("scheduled.bin"));
            harness.Manager.ScheduleRow(row, DateTime.UtcNow.AddHours(4));

            harness.BuildMenu(row);
            var startNowItem = FindMenuItemByAutomationId(harness.RowMenu, "RowMenu_StartNow");
            startNowItem.RaiseEvent(new RoutedEventArgs(MenuItem.ClickEvent));

            Assert.Null(row.ScheduledStartUtc);
            Assert.DoesNotContain(row, harness.Manager.PendingScheduleRows());
            return Task.CompletedTask;
        });
    }

    private sealed class Harness : IDisposable
    {
        public string TempDir { get; }
        public MainWindow Window { get; }
        public DownloadManager Manager { get; }
        public AppSettings Settings { get; }
        public ContextMenu RowMenu { get; }

        public Harness()
        {
            TempDir = Path.Combine(Path.GetTempPath(), "gannet-sched-menu-" + Guid.NewGuid().ToString("N"));
            Directory.CreateDirectory(TempDir);

            Window = new MainWindow();
            Application.Current!.MainWindow = Window;
            Manager = (DownloadManager)(GetField(Window, "_manager")
                ?? throw new InvalidOperationException("MainWindow has no _manager"));
            Settings = (AppSettings)(GetField(Window, "_settings")
                ?? throw new InvalidOperationException("MainWindow has no _settings"));
            Settings.CloseToTray = false;
            Settings.ConfirmExitWhenDownloading = false;
            Settings.BytesQuotaPerDay = 0;
            Settings.DefaultDirectory = TempDir;

            RowMenu = (ContextMenu)(GetField(Window, "RowMenu")
                ?? throw new InvalidOperationException("MainWindow has no RowMenu"));
        }

        public void BuildMenu(DownloadRow row)
        {
            var method = typeof(MainWindow).GetMethod(
                "BuildRowMenu",
                BindingFlags.Instance | BindingFlags.NonPublic)
                ?? throw new InvalidOperationException("MainWindow has no BuildRowMenu");
            method.Invoke(Window, new object[] { row });
        }

        public DownloadRow AddQueuedRow(string url)
        {
            var target = Path.Combine(TempDir, Guid.NewGuid().ToString("N") + ".bin");
            File.WriteAllBytes(target, Array.Empty<byte>());
            var row = new DownloadRow
            {
                Url = url,
                TargetPath = target,
                Queue = QueueNames.MainQueueKey,
                State = DownloadState.Queued,
                NeedsFreshProbe = true
            };
            row.NoteProgress(0, 1_000_000);
            Manager.Rows.Add(row);
            return row;
        }

        public void Dispose()
        {
            try
            {
                if (GetField(Window, "_queueSchedulerTimer") is DispatcherTimer timer)
                    timer.Stop();
            }
            catch { }

            try
            {
                SetField(Window, "_bypassExitPrompt", true);
                SetField(Window, "_bypassCloseToTray", true);
                Window.Close();
            }
            catch { }

            try
            {
                if (Directory.Exists(TempDir))
                    Directory.Delete(TempDir, recursive: true);
            }
            catch { }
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
    }

    private sealed class BlackholeServer : IDisposable
    {
        private readonly TcpListener _listener;
        private readonly CancellationTokenSource _cts = new();
        private readonly List<TcpClient> _clients = new();
        private readonly object _gate = new();
        private readonly int _port;

        public BlackholeServer()
        {
            _listener = new TcpListener(IPAddress.Loopback, 0);
            _listener.Start();
            _port = ((IPEndPoint)_listener.LocalEndpoint).Port;
            _ = Task.Run(AcceptLoopAsync);
        }

        public string Url(string fileName) => $"http://127.0.0.1:{_port}/{fileName}";

        private async Task AcceptLoopAsync()
        {
            while (!_cts.IsCancellationRequested)
            {
                try
                {
                    var client = await _listener.AcceptTcpClientAsync(_cts.Token).ConfigureAwait(false);
                    lock (_gate)
                    {
                        if (_cts.IsCancellationRequested)
                        {
                            client.Dispose();
                            break;
                        }
                        _clients.Add(client);
                    }
                }
                catch
                {
                    break;
                }
            }
        }

        public void Dispose()
        {
            _cts.Cancel();
            try { _listener.Stop(); } catch { }
            lock (_gate)
            {
                foreach (var client in _clients)
                {
                    try { client.Dispose(); } catch { }
                }
                _clients.Clear();
            }
            _cts.Dispose();
        }
    }
}
