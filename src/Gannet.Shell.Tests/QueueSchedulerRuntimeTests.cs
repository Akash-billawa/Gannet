using System.IO;
using System.Net;
using System.Net.Sockets;
using System.Reflection;
using System.Windows;
using System.Windows.Threading;
using Gannet.Core.Queues;
using Gannet.Core.Schedules;
using Xunit;

namespace Gannet.Shell.Tests;

[Collection("WpfApplication")]
public sealed class QueueSchedulerRuntimeTests : IClassFixture<WpfApplicationFixture>
{
    private readonly WpfApplicationFixture _wpf;

    public QueueSchedulerRuntimeTests(WpfApplicationFixture wpf)
    {
        _wpf = wpf;
    }

    [Fact]
    public void StartsAtStartTime_AndStopsAfterMidnight()
    {
        _wpf.Run(() =>
        {
            Assert.Equal(DayOfWeek.Monday, new DateTime(2026, 12, 14).DayOfWeek);

            using var server = new BlackholeServer();
            using var harness = new SchedulerTestHarness();
            var window = harness.Window;
            var fakeNow = new DateTime(2026, 12, 14, 21, 59, 0);
            window.QueueClock = () => fakeNow;
            window.QueueTimeZone = TimeZoneInfo.Utc;

            var def = new QueueDefinition
            {
                Name = "CustomNight",
                StartTime = "22:00",
                StopTime = "06:00",
                Days = (int)ScheduleDays.EveryDay,
                MissedPolicy = "start",
                IsPeriodic = false
            };
            harness.SeedQueue(def);
            harness.AddPausedRow(def.Name, server.Url("night.bin"));

            window.EvaluateQueueForTests(def, fakeNow);
            Assert.Equal(0, window.QueueStartCountForTests(def.Name));
            Assert.False(window.IsQueueActiveForTests(def.Name));

            fakeNow = new DateTime(2026, 12, 14, 22, 0, 0);
            window.EvaluateQueueForTests(def, fakeNow);
            Assert.Equal(1, window.QueueStartCountForTests(def.Name));
            Assert.True(window.IsQueueActiveForTests(def.Name));
            Assert.Equal("2026-12-14", def.LastStartDay);

            fakeNow = new DateTime(2026, 12, 14, 22, 30, 0);
            window.EvaluateQueueForTests(def, fakeNow);
            Assert.Equal(1, window.QueueStartCountForTests(def.Name));
            Assert.True(window.IsQueueActiveForTests(def.Name));

            fakeNow = new DateTime(2026, 12, 15, 5, 59, 0);
            window.EvaluateQueueForTests(def, fakeNow);
            Assert.True(window.IsQueueActiveForTests(def.Name));
            Assert.Equal(1, window.QueueStartCountForTests(def.Name));

            fakeNow = new DateTime(2026, 12, 15, 6, 0, 0);
            window.EvaluateQueueForTests(def, fakeNow);
            Assert.False(window.IsQueueActiveForTests(def.Name));
            Assert.Equal(1, window.QueueStartCountForTests(def.Name));
            return Task.CompletedTask;
        });
    }

    [Fact]
    public void MissedRun_StartsOnceWhenOpened()
    {
        _wpf.Run(() =>
        {
            using var server = new BlackholeServer();
            using var harness = new SchedulerTestHarness();
            var window = harness.Window;
            var fakeNow = new DateTime(2026, 12, 15, 1, 0, 0);
            window.QueueClock = () => fakeNow;
            window.QueueTimeZone = TimeZoneInfo.Utc;
            window.SetRunStartedUtcForTests(new DateTime(2026, 12, 15, 1, 0, 0, DateTimeKind.Utc));

            var def = new QueueDefinition
            {
                Name = "CustomMissedStart",
                StartTime = "22:00",
                StopTime = "06:00",
                Days = (int)ScheduleDays.EveryDay,
                MissedPolicy = "start",
                IsPeriodic = false
            };
            harness.SeedQueue(def);
            harness.AddPausedRow(def.Name, server.Url("missed-start.bin"));

            window.EvaluateQueueForTests(def, fakeNow);
            Assert.Equal(1, window.QueueStartCountForTests(def.Name));
            Assert.True(window.IsQueueActiveForTests(def.Name));
            Assert.Equal("2026-12-14", def.LastStartDay);

            fakeNow = new DateTime(2026, 12, 15, 1, 5, 0);
            window.EvaluateQueueForTests(def, fakeNow);
            Assert.Equal(1, window.QueueStartCountForTests(def.Name));
            return Task.CompletedTask;
        });
    }

    [Fact]
    public void MissedRun_SkipPolicy_NeverStarts()
    {
        _wpf.Run(() =>
        {
            using var server = new BlackholeServer();
            using var harness = new SchedulerTestHarness();
            var window = harness.Window;
            var fakeNow = new DateTime(2026, 12, 15, 1, 0, 0);
            window.QueueClock = () => fakeNow;
            window.QueueTimeZone = TimeZoneInfo.Utc;
            window.SetRunStartedUtcForTests(new DateTime(2026, 12, 15, 1, 0, 0, DateTimeKind.Utc));

            var def = new QueueDefinition
            {
                Name = "CustomMissedSkip",
                StartTime = "22:00",
                StopTime = "06:00",
                Days = (int)ScheduleDays.EveryDay,
                MissedPolicy = "skip",
                IsPeriodic = false
            };
            harness.SeedQueue(def);
            harness.AddPausedRow(def.Name, server.Url("missed-skip.bin"));

            window.EvaluateQueueForTests(def, fakeNow);
            Assert.Equal(0, window.QueueStartCountForTests(def.Name));
            Assert.False(window.IsQueueActiveForTests(def.Name));
            return Task.CompletedTask;
        });
    }

    [Fact]
    public void PausedSchedule_NeverFires()
    {
        _wpf.Run(() =>
        {
            using var server = new BlackholeServer();
            using var harness = new SchedulerTestHarness();
            var window = harness.Window;
            var fakeNow = new DateTime(2026, 12, 14, 22, 30, 0);
            window.QueueClock = () => fakeNow;
            window.QueueTimeZone = TimeZoneInfo.Utc;

            var def = new QueueDefinition
            {
                Name = "CustomPaused",
                StartTime = "22:00",
                StopTime = "06:00",
                Days = (int)ScheduleDays.EveryDay,
                MissedPolicy = "start",
                SchedulePaused = true,
                IsPeriodic = false
            };
            harness.SeedQueue(def);
            harness.AddPausedRow(def.Name, server.Url("paused.bin"));

            window.EvaluateQueueForTests(def, fakeNow);
            Assert.Equal(0, window.QueueStartCountForTests(def.Name));
            Assert.False(window.IsQueueActiveForTests(def.Name));
            return Task.CompletedTask;
        });
    }

    [Fact]
    public void PeriodicHourly_MainQueue_RepeatsAndStops()
    {
        _wpf.Run(() =>
        {
            using var server = new BlackholeServer();
            using var harness = new SchedulerTestHarness();
            var window = harness.Window;
            var fakeNow = new DateTime(2026, 12, 14, 22, 0, 0);
            window.QueueClock = () => fakeNow;
            window.QueueTimeZone = TimeZoneInfo.Utc;

            var def = new QueueDefinition
            {
                Name = QueueNames.MainQueueKey,
                StartTime = "22:00",
                StopTime = "06:00",
                Days = (int)ScheduleDays.EveryDay,
                MissedPolicy = "start",
                IsPeriodic = true,
                PeriodMinutes = 60
            };
            harness.SeedQueue(def);
            var firstRow = harness.AddPausedRow(def.Name, server.Url("periodic-1.bin"));

            window.EvaluateQueueForTests(def, fakeNow);
            Assert.Equal(1, window.QueueStartCountForTests(def.Name));
            Assert.True(window.IsQueueActiveForTests(def.Name));

            // Drain the first cycle so the next periodic tick can re-evaluate
            // startability against an inactive queue, then seed work for 23:00.
            harness.Manager.Pause(firstRow, userInitiated: false);
            firstRow.SetTerminated(DownloadState.Completed);
            fakeNow = new DateTime(2026, 12, 14, 22, 15, 0);
            window.EvaluateQueueForTests(def, fakeNow);
            Assert.False(window.IsQueueActiveForTests(def.Name));
            harness.AddPausedRow(def.Name, server.Url("periodic-2.bin"));

            fakeNow = new DateTime(2026, 12, 14, 22, 30, 0);
            window.EvaluateQueueForTests(def, fakeNow);
            Assert.Equal(1, window.QueueStartCountForTests(def.Name));

            fakeNow = new DateTime(2026, 12, 14, 23, 0, 0);
            window.EvaluateQueueForTests(def, fakeNow);
            Assert.Equal(2, window.QueueStartCountForTests(def.Name));
            Assert.True(window.IsQueueActiveForTests(def.Name));

            fakeNow = new DateTime(2026, 12, 15, 6, 0, 0);
            window.EvaluateQueueForTests(def, fakeNow);
            Assert.False(window.IsQueueActiveForTests(def.Name));
            Assert.Equal(2, window.QueueStartCountForTests(def.Name));
            return Task.CompletedTask;
        });
    }

    [Fact]
    public void ClockJumpBack_NoDoubleStart()
    {
        _wpf.Run(() =>
        {
            using var server = new BlackholeServer();
            using var harness = new SchedulerTestHarness();
            var window = harness.Window;
            var fakeNow = new DateTime(2026, 12, 14, 22, 30, 0);
            window.QueueClock = () => fakeNow;
            window.QueueTimeZone = TimeZoneInfo.Utc;

            var def = new QueueDefinition
            {
                Name = "CustomClockJump",
                StartTime = "22:00",
                StopTime = "06:00",
                Days = (int)ScheduleDays.EveryDay,
                MissedPolicy = "start",
                IsPeriodic = false
            };
            harness.SeedQueue(def);
            harness.AddPausedRow(def.Name, server.Url("jump.bin"));

            window.EvaluateQueueForTests(def, fakeNow);
            Assert.Equal(1, window.QueueStartCountForTests(def.Name));
            Assert.True(window.IsQueueActiveForTests(def.Name));
            Assert.Equal("2026-12-14", def.LastStartDay);

            fakeNow = new DateTime(2026, 12, 14, 22, 15, 0);
            window.EvaluateQueueForTests(def, fakeNow);
            Assert.Equal(1, window.QueueStartCountForTests(def.Name));

            fakeNow = new DateTime(2026, 12, 15, 6, 30, 0);
            window.EvaluateQueueForTests(def, fakeNow);
            Assert.False(window.IsQueueActiveForTests(def.Name));
            Assert.Equal(1, window.QueueStartCountForTests(def.Name));
            return Task.CompletedTask;
        });
    }

    [Fact]
    public void TimeZoneChange_NoDoubleStart()
    {
        _wpf.Run(() =>
        {
            using var server = new BlackholeServer();
            using var harness = new SchedulerTestHarness();
            var window = harness.Window;
            var instant = new DateTimeOffset(2026, 12, 14, 22, 30, 0, TimeSpan.Zero);

            window.QueueTimeZone = TimeZoneInfo.Utc;
            var fakeNow = TimeZoneInfo.ConvertTime(instant, window.QueueTimeZone).DateTime;
            window.QueueClock = () => fakeNow;

            var def = new QueueDefinition
            {
                Name = "CustomTzChange",
                StartTime = "22:00",
                StopTime = "06:00",
                Days = (int)ScheduleDays.EveryDay,
                MissedPolicy = "start",
                IsPeriodic = false
            };
            harness.SeedQueue(def);
            harness.AddPausedRow(def.Name, server.Url("tz.bin"));

            window.EvaluateQueueForTests(def, fakeNow);
            Assert.Equal(1, window.QueueStartCountForTests(def.Name));
            Assert.True(window.IsQueueActiveForTests(def.Name));
            Assert.Equal("2026-12-14", def.LastStartDay);

            var utcPlus14 = TimeZoneInfo.CreateCustomTimeZone("TestPlus14", TimeSpan.FromHours(14), "UTC+14", "UTC+14");
            window.QueueTimeZone = utcPlus14;
            fakeNow = TimeZoneInfo.ConvertTime(instant, utcPlus14).DateTime;
            window.EvaluateQueueForTests(def, fakeNow);
            Assert.Equal(1, window.QueueStartCountForTests(def.Name));

            window.QueueTimeZone = TimeZoneInfo.Utc;
            fakeNow = TimeZoneInfo.ConvertTime(instant, TimeZoneInfo.Utc).DateTime;
            window.EvaluateQueueForTests(def, fakeNow);
            Assert.Equal(1, window.QueueStartCountForTests(def.Name));
            return Task.CompletedTask;
        });
    }

    private sealed class SchedulerTestHarness : IDisposable
    {
        private readonly string _tempDir;
        public MainWindow Window { get; }
        public DownloadManager Manager { get; }
        public AppSettings Settings { get; }

        public SchedulerTestHarness()
        {
            _tempDir = Path.Combine(Path.GetTempPath(), "gannet-sched-test-" + Guid.NewGuid().ToString("N"));
            Directory.CreateDirectory(_tempDir);

            Window = new MainWindow();
            Application.Current!.MainWindow = Window;
            Manager = (DownloadManager)(GetField(Window, "_manager")
                ?? throw new InvalidOperationException("MainWindow has no _manager"));
            Settings = (AppSettings)(GetField(Window, "_settings")
                ?? throw new InvalidOperationException("MainWindow has no _settings"));
            Settings.CloseToTray = false;
            Settings.ConfirmExitWhenDownloading = false;
            Settings.BytesQuotaPerDay = 0;
        }

        public void SeedQueue(QueueDefinition def)
        {
            Settings.Queues.RemoveAll(q => string.Equals(q.Name, def.Name, StringComparison.Ordinal));
            Settings.Queues.Add(def);
            if (!QueueNames.IsMainQueue(def.Name)
                && !Settings.NamedQueues.Contains(def.Name, StringComparer.Ordinal))
            {
                Settings.NamedQueues.Add(def.Name);
            }
        }

        public DownloadRow AddPausedRow(string queueName, string url)
        {
            var target = Path.Combine(_tempDir, Guid.NewGuid().ToString("N") + ".bin");
            File.WriteAllBytes(target, Array.Empty<byte>());
            var row = new DownloadRow
            {
                Url = url,
                TargetPath = target,
                Queue = queueName,
                State = DownloadState.Paused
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
                if (Directory.Exists(_tempDir))
                    Directory.Delete(_tempDir, recursive: true);
            }
            catch { }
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
