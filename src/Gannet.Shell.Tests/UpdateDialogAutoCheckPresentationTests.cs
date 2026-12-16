using System.IO;
using System.Windows.Threading;
using Gannet.Core.I18n;
using Gannet.Core.Persistence;
using Gannet.Core.Updates;
using Gannet.Shell.Views;
using Xunit;

namespace Gannet.Shell.Tests;

// FF-0012: the startup check hands its already verified result to the Updates
// window, so the window must render it without issuing a second request.
public class UpdateDialogAutoCheckPresentationTests
{
    private sealed class RecordingUpdates : IUpdateClient
    {
        public int CheckCount { get; private set; }

        public Task<UpdateCheckResult> CheckForUpdatesAsync(Uri manifestUrl, string currentVersion,
            bool isManualCheck = false, CancellationToken ct = default)
        {
            CheckCount++;
            return Task.FromResult(new UpdateCheckResult(UpdateCheckOutcome.UpToDate, null, null, null));
        }

        public bool ShouldRunScheduledCheck(DateTimeOffset nowUtc) => false;

        public Task SnoozeUpdateAsync(SemanticVersion version, TimeSpan? duration = null,
            CancellationToken ct = default) => Task.CompletedTask;

        public Task<StagedUpdateResult> DownloadAndStageUpdateAsync(UpdateManifest manifest,
            Uri installerUri, string stagingRoot, CancellationToken ct = default)
            => Task.FromResult(new StagedUpdateResult(false, null, "ERR_TEST", "not used"));
    }

    private static UpdateManifest Manifest() => new(
        "9.9.9", "stable", DateTimeOffset.UtcNow.AddMinutes(-5), DateTimeOffset.UtcNow.AddDays(30),
        "Release notes.", "https://updates.gannet.app/Gannet-9.9.9.exe", new string('A', 64), 4096);

    private static void RunStaPumped(Func<Task> action)
    {
        Exception? failure = null;
        var thread = new Thread(() =>
        {
            try
            {
                var dispatcher = Dispatcher.CurrentDispatcher;
                SynchronizationContext.SetSynchronizationContext(new DispatcherSynchronizationContext(dispatcher));
                dispatcher.InvokeAsync(async () =>
                {
                    try { await action(); }
                    catch (Exception ex) { failure = ex; }
                    finally { dispatcher.InvokeShutdown(); }
                });
                Dispatcher.Run();
            }
            catch (Exception ex) { failure = ex; }
        });
        thread.SetApartmentState(ApartmentState.STA);
        thread.Start();
        Assert.True(thread.Join(TimeSpan.FromSeconds(30)), "STA test timed out");
        if (failure is not null) System.Runtime.ExceptionServices.ExceptionDispatchInfo.Capture(failure).Throw();
    }

    [Fact]
    public void PresentingStartupResult_ShowsAvailableUpdate_WithoutSecondRequest()
    {
        var root = Path.Combine(Path.GetTempPath(), "gannet-startup-update-" + Guid.NewGuid().ToString("N"));
        try
        {
            var store = new AtomicJsonStore(new PersistenceOptions { DataRootPath = root });
            var updates = new RecordingUpdates();
            var manifest = Manifest();
            var result = new UpdateCheckResult(UpdateCheckOutcome.UpdateAvailable, manifest, null, null);

            RunStaPumped(async () =>
            {
                var dialog = new UpdateDialog(updates, store, new LocalizationService(),
                    new SemanticVersion(1, 2, 3), new Uri("https://updates.gannet.app/stable.json"), root);
                await dialog.PresentAutoCheckResultAsync(result);
                Assert.Equal(0, updates.CheckCount);
                Assert.NotNull(dialog.Manifest);
                Assert.Equal("9.9.9", dialog.Manifest!.Version);
                Assert.True(dialog.CanDownload);
                Assert.Contains("signed", dialog.Status, StringComparison.OrdinalIgnoreCase);
                Assert.Contains("Update available", dialog.LogText, StringComparison.OrdinalIgnoreCase);
                dialog.Close();
            });
        }
        finally { try { Directory.Delete(root, true); } catch { } }
    }

    [Fact]
    public void UpToDateResult_LeavesTheWindowUntouched()
    {
        var root = Path.Combine(Path.GetTempPath(), "gannet-startup-update-" + Guid.NewGuid().ToString("N"));
        try
        {
            var store = new AtomicJsonStore(new PersistenceOptions { DataRootPath = root });
            var updates = new RecordingUpdates();

            RunStaPumped(async () =>
            {
                var dialog = new UpdateDialog(updates, store, new LocalizationService(),
                    new SemanticVersion(1, 2, 3), new Uri("https://updates.gannet.app/stable.json"), root);
                await dialog.PresentAutoCheckResultAsync(
                    new UpdateCheckResult(UpdateCheckOutcome.UpToDate, null, null, null));
                Assert.Equal(0, updates.CheckCount);
                Assert.Null(dialog.Manifest);
                Assert.False(dialog.CanDownload);
                dialog.Close();
            });
        }
        finally { try { Directory.Delete(root, true); } catch { } }
    }
}
