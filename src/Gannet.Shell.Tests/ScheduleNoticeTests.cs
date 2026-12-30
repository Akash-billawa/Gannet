using System.IO;
using System.Net.Http;
using System.Windows;
using Xunit;

namespace Gannet.Shell.Tests;

[Collection("WpfApplication")]
public sealed class ScheduleNoticeTests
{
    private readonly WpfApplicationFixture _wpf;

    public ScheduleNoticeTests(WpfApplicationFixture wpf)
    {
        _wpf = wpf;
    }

    [Fact]
    public void ShouldShowScheduleRefreshNote_IsTrueOnlyForCookiesOrReferrer()
    {
        Assert.False(FileInfoDialog.ShouldShowScheduleRefreshNote(null, null));
        Assert.False(FileInfoDialog.ShouldShowScheduleRefreshNote(new List<BrowserCookie>(), ""));
        Assert.False(FileInfoDialog.ShouldShowScheduleRefreshNote(null, "  "));

        var cookies = new List<BrowserCookie>
        {
            new BrowserCookie { Name = "session", Value = "x", Domain = "example.test", Path = "/" }
        };
        Assert.True(FileInfoDialog.ShouldShowScheduleRefreshNote(cookies, null));
        Assert.True(FileInfoDialog.ShouldShowScheduleRefreshNote(null, "https://example.test/page"));
    }

    [Fact]
    public void SchedulePanel_RefreshNote_VisibilityTracksCaptureData()
    {
        _wpf.Run(() =>
        {
            var tempDir = Path.Combine(Path.GetTempPath(), "gannet-sched-note-" + Guid.NewGuid().ToString("N"));
            Directory.CreateDirectory(tempDir);
            try
            {
                var settings = new AppSettings
                {
                    DefaultDirectory = tempDir,
                    TempDirectory = tempDir
                };
                var cookies = new List<BrowserCookie>
                {
                    new BrowserCookie { Name = "session", Value = "x", Domain = "example.test", Path = "/" }
                };

                using var http = new HttpClient();
                AssertVisibility(settings, http, cookies, null, Visibility.Visible);
                AssertVisibility(settings, http, null, "https://example.test/page", Visibility.Visible);
                AssertVisibility(settings, http, null, null, Visibility.Collapsed);
            }
            finally
            {
                try
                {
                    if (Directory.Exists(tempDir))
                        Directory.Delete(tempDir, recursive: true);
                }
                catch { }
            }
            return Task.CompletedTask;
        });
    }

    private static void AssertVisibility(
        AppSettings settings,
        HttpClient http,
        IReadOnlyList<BrowserCookie>? cookies,
        string? referrer,
        Visibility expected)
    {
        var dialog = new FileInfoDialog(
            settings,
            http,
            presetUrl: null,
            browserCookies: cookies,
            browserReferrer: referrer);
        try
        {
            dialog.OpenSchedulePanel();
            Assert.Equal(expected, dialog.ScheduleRefreshNote.Visibility);
        }
        finally
        {
            try { dialog.Close(); } catch { }
        }
    }
}
