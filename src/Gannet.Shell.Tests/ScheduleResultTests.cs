using System.IO;
using System.Reflection;
using System.Text.Json;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Threading;
using Gannet.Core.Queues;
using Xunit;

namespace Gannet.Shell.Tests;

[Collection("WpfApplication")]
public sealed class ScheduleResultTests
{
    private readonly WpfApplicationFixture _wpf;

    public ScheduleResultTests(WpfApplicationFixture wpf)
    {
        _wpf = wpf;
    }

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
        return File.ReadAllText(path);
    }

    private static void InvokeRunFileInfoResult(MainWindow window, FileInfoDialog.Result result, bool startNow = false, FileInfoDialog? dialog = null)
    {
        var method = typeof(MainWindow).GetMethod(
            "RunFileInfoResult",
            BindingFlags.Instance | BindingFlags.NonPublic);
        Assert.NotNull(method);
        method!.Invoke(window, new object?[] { result, startNow, dialog });
    }

    private static FileInfoDialog.Result MakeResult(
        string url,
        string saveDir,
        string queue = "General",
        string fileName = "file.bin",
        string? streamType = null,
        IReadOnlyList<FileInfoDialog.MegaBatchFile>? megaBatchFiles = null,
        FileInfoDialog.ScheduleSelection schedule = FileInfoDialog.ScheduleSelection.None,
        DateTime? scheduledStartUtc = null)
        => new(
            url,
            "General",
            saveDir,
            4,
            null,
            fileName,
            "",
            "",
            false,
            Queue: queue,
            StreamType: streamType,
            MegaBatchFiles: megaBatchFiles,
            Schedule: schedule,
            ScheduledStartUtc: scheduledStartUtc);

    [Fact]
    public void RunFileInfoResult_ScheduleStartAt_ParksRowAndShowsOneToast()
    {
        _wpf.Run(() =>
        {
            using var harness = new Harness();
            var utc = DateTime.SpecifyKind(DateTime.UtcNow.AddHours(3), DateTimeKind.Utc);
            var result = MakeResult(
                "http://127.0.0.1:9/scheduled.bin",
                harness.TempDir,
                queue: "General",
                fileName: "scheduled.bin",
                schedule: FileInfoDialog.ScheduleSelection.StartAt,
                scheduledStartUtc: utc);

            InvokeRunFileInfoResult(harness.Window, result, startNow: false);

            var row = Assert.Single(harness.Manager.Rows);
            Assert.Equal(DownloadState.Queued, row.State);
            Assert.True(row.IsDeferred);
            Assert.False(row.IsHeld);
            Assert.Equal(utc, row.ScheduledStartUtc);
            Assert.Equal(QueueNames.MainQueueKey, row.Queue);
            Assert.Equal(utc, harness.Manager.NextScheduledStartUtc());
            Assert.Equal(0, harness.Manager.ReleaseDueScheduledRows(utc.AddMinutes(-1)));
            Assert.Equal(DownloadState.Queued, row.State);
            Assert.True(row.IsDeferred);

            var expectedText = Strings.Format("toast-scheduled-format", ScheduleTimeFormat.DayTime(utc));
            Assert.Equal(expectedText, harness.ToastMessage.Text);
            Assert.Equal(Visibility.Visible, harness.ToastContainer.Visibility);
            Assert.Equal(Visibility.Visible, harness.ToastActionButton.Visibility);
            Assert.Equal(Strings.Get("view"), harness.ToastActionButton.Content as string);
            Assert.False(harness.Window.IsVisible);
            Assert.Equal(expectedText, harness.StatusLine.Text);
            return Task.CompletedTask;
        });
    }

    [Fact]
    public void RunFileInfoResult_ScheduleQueue_AddsDeferredToChosenQueue_NoScheduleUtc_NoToast()
    {
        _wpf.Run(() =>
        {
            using var harness = new Harness();
            var result = MakeResult(
                "http://127.0.0.1:9/queued.bin",
                harness.TempDir,
                queue: "night",
                fileName: "queued.bin",
                schedule: FileInfoDialog.ScheduleSelection.Queue,
                scheduledStartUtc: null);

            InvokeRunFileInfoResult(harness.Window, result, startNow: false);

            var row = Assert.Single(harness.Manager.Rows);
            Assert.Equal(QueueNames.NormalizeKey("night"), row.Queue);
            Assert.True(row.IsDeferred);
            Assert.Equal(DownloadState.Queued, row.State);
            Assert.Null(row.ScheduledStartUtc);
            Assert.Null(harness.Manager.NextScheduledStartUtc());
            Assert.NotEqual(Visibility.Visible, harness.ToastContainer.Visibility);
            return Task.CompletedTask;
        });
    }

    [Fact]
    public void RunFileInfoResult_ScheduleStartAt_MegaFolder_SchedulesEveryChild_OneToast()
    {
        _wpf.Run(() =>
        {
            using var harness = new Harness();
            var utc = DateTime.SpecifyKind(DateTime.UtcNow.AddHours(3), DateTimeKind.Utc);
            var files = new[]
            {
                new FileInfoDialog.MegaBatchFile("http://127.0.0.1:9/a.bin", "a.bin", 10, "application/octet-stream"),
                new FileInfoDialog.MegaBatchFile("http://127.0.0.1:9/b.bin", "b.bin", 20, "application/octet-stream")
            };
            var result = MakeResult(
                "http://127.0.0.1:9/folder",
                harness.TempDir,
                fileName: "Folder",
                streamType: "mega-folder",
                megaBatchFiles: files,
                schedule: FileInfoDialog.ScheduleSelection.StartAt,
                scheduledStartUtc: utc);

            InvokeRunFileInfoResult(harness.Window, result, startNow: false);

            Assert.Equal(2, harness.Manager.Rows.Count);
            foreach (var row in harness.Manager.Rows)
            {
                Assert.Equal(utc, row.ScheduledStartUtc);
                Assert.Equal(DownloadState.Queued, row.State);
                Assert.True(row.IsDeferred);
            }

            var expectedText = Strings.Format("toast-scheduled-format", ScheduleTimeFormat.DayTime(utc));
            Assert.Equal(Visibility.Visible, harness.ToastContainer.Visibility);
            Assert.Equal(expectedText, harness.ToastMessage.Text);
            Assert.Equal(expectedText, harness.StatusLine.Text);
            return Task.CompletedTask;
        });
    }

    [Fact]
    public void OnStopAll_ShowsScheduledToast_WithCount()
    {
        _wpf.Run(() =>
        {
            using var harness = new Harness();
            var rowA = new DownloadRow
            {
                Url = "http://127.0.0.1:9/a.bin",
                TargetPath = Path.Combine(harness.TempDir, "a.bin"),
                Queue = QueueNames.MainQueueKey
            };
            var rowB = new DownloadRow
            {
                Url = "http://127.0.0.1:9/b.bin",
                TargetPath = Path.Combine(harness.TempDir, "b.bin"),
                Queue = QueueNames.MainQueueKey
            };
            harness.Manager.Rows.Add(rowA);
            harness.Manager.Rows.Add(rowB);
            harness.Manager.ScheduleRow(rowA, DateTime.UtcNow.AddHours(2));
            harness.Manager.ScheduleRow(rowB, DateTime.UtcNow.AddHours(3));

            var method = typeof(MainWindow).GetMethod("OnStopAll", BindingFlags.Instance | BindingFlags.NonPublic);
            Assert.NotNull(method);
            method!.Invoke(harness.Window, new object?[] { null, new RoutedEventArgs() });

            Assert.Equal(Strings.Format("stop-all-scheduled-still-start-format", 2), harness.ToastMessage.Text);
            Assert.Equal(Visibility.Visible, harness.ToastContainer.Visibility);
            Assert.Equal(DownloadState.Queued, rowA.State);
            Assert.Equal(DownloadState.Queued, rowB.State);
            return Task.CompletedTask;
        });
    }

    [Fact]
    public void OnStopAll_ShowsNoScheduledToast_WhenNoneScheduled()
    {
        _wpf.Run(() =>
        {
            using var harness = new Harness();
            var method = typeof(MainWindow).GetMethod("OnStopAll", BindingFlags.Instance | BindingFlags.NonPublic);
            Assert.NotNull(method);
            method!.Invoke(harness.Window, new object?[] { null, new RoutedEventArgs() });

            Assert.Equal(Visibility.Collapsed, harness.ToastContainer.Visibility);
            return Task.CompletedTask;
        });
    }

    [Fact]
    public void SourceContracts_ScheduleResultWiring()
    {
        var mainWindow = ReadRepoFile("src", "Gannet.Shell", "MainWindow.xaml.cs");
        Assert.Contains("ShowScheduleToast", mainWindow, StringComparison.Ordinal);
        Assert.Contains("_manager.ScheduleRow(", mainWindow, StringComparison.Ordinal);
        Assert.Contains("ShowScheduleToast(", mainWindow, StringComparison.Ordinal);
        Assert.Contains("dialog.EditQueuesRequested = key => OpenQueueScheduler(key, dialog);", mainWindow, StringComparison.Ordinal);
        Assert.Contains("if (!standalone && capture is null)", mainWindow, StringComparison.Ordinal);
        Assert.Contains("RunFileInfoResult(result, dialog.StartNow, dialog)", mainWindow, StringComparison.Ordinal);
        Assert.Contains("TryCompleteCapture", mainWindow, StringComparison.Ordinal);
        Assert.DoesNotContain("Deferred: !startNow && !pickerPending", mainWindow, StringComparison.Ordinal);

        var queueScheduler = ReadRepoFile("src", "Gannet.Shell", "QueueScheduler.cs");
        Assert.Contains("OpenQueueScheduler(string? initialQueue = null, Window? owner = null)", queueScheduler, StringComparison.Ordinal);
        Assert.Contains("Owner = owner ?? this", queueScheduler, StringComparison.Ordinal);

        foreach (var locale in new[] { "en.json", "de.json", "es.json", "fr.json", "ru.json" })
        {
            var json = ReadRepoFile("local", locale);
            using var doc = JsonDocument.Parse(json);
            Assert.True(
                doc.RootElement.TryGetProperty("toast-scheduled-format", out var value),
                $"Missing toast-scheduled-format in local/{locale}");
            var text = value.GetString();
            Assert.False(string.IsNullOrWhiteSpace(text), $"Empty toast-scheduled-format in local/{locale}");
            Assert.Contains("{0}", text!, StringComparison.Ordinal);
        }
    }

    private sealed class Harness : IDisposable
    {
        public string TempDir { get; }
        public MainWindow Window { get; }
        public DownloadManager Manager { get; }
        public AppSettings Settings { get; }
        public TextBlock ToastMessage { get; }
        public FrameworkElement ToastContainer { get; }
        public Button ToastActionButton { get; }
        public TextBlock StatusLine { get; }

        public Harness()
        {
            TempDir = Path.Combine(Path.GetTempPath(), "gannet-sched-res-" + Guid.NewGuid().ToString("N"));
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

            ToastMessage = (TextBlock)(GetField(Window, "ToastMessage")
                ?? throw new InvalidOperationException("MainWindow has no ToastMessage"));
            ToastContainer = (FrameworkElement)(GetField(Window, "ToastContainer")
                ?? throw new InvalidOperationException("MainWindow has no ToastContainer"));
            ToastActionButton = (Button)(GetField(Window, "ToastActionButton")
                ?? throw new InvalidOperationException("MainWindow has no ToastActionButton"));
            StatusLine = (TextBlock)(GetField(Window, "StatusLine")
                ?? throw new InvalidOperationException("MainWindow has no StatusLine"));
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
}
