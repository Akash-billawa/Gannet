using System.IO;
using System.Net;
using System.Net.Http;
using System.Reflection;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Threading;
using System.Xml.Linq;
using Gannet.Core.QrTransfer;
using Xunit;

namespace Gannet.Shell.Tests;

/// <summary>
/// Contract and pure-logic tests for MainWindow multi-QR transfer wiring and Shell QR helpers.
/// </summary>
public class QrTransferUiTests
{
    private static string ShellSourcePath(string relative) => Path.GetFullPath(
        Path.Combine(AppContext.BaseDirectory, "..", "..", "..", "..", "Gannet.Shell", relative));

    private static string ReadShellSource(string relative) =>
        File.ReadAllText(ShellSourcePath(relative));

    private static string? GetAttributeValue(XElement element, string localName) =>
        element.Attributes().FirstOrDefault(a => a.Name.LocalName == localName)?.Value;

    private static string ExtractMethodBody(string source, string signature, string nextMethodSignature)
    {
        var start = source.IndexOf(signature, StringComparison.Ordinal);
        Assert.True(start >= 0, $"Method signature not found: {signature}");

        var end = source.IndexOf(nextMethodSignature, start, StringComparison.Ordinal);
        Assert.True(end > start, $"Expected {nextMethodSignature} after {signature}.");

        return source[start..end];
    }

    [Fact]
    public void MainWindowXaml_HasBothQrMenuItemsAndToolbarButtons()
    {
        var doc = XDocument.Load(ShellSourcePath("MainWindow.xaml"));

        var shareMenu = Assert.Single(doc.Descendants()
            .Where(e => e.Name.LocalName == "MenuItem" &&
                        GetAttributeValue(e, "AutomationProperties.AutomationId") == "MenuShareViaQr"));
        Assert.Equal("OnShareViaQr", GetAttributeValue(shareMenu, "Click"));

        var importMenu = Assert.Single(doc.Descendants()
            .Where(e => e.Name.LocalName == "MenuItem" &&
                        GetAttributeValue(e, "AutomationProperties.AutomationId") == "MenuImportQrTransfer"));
        Assert.Equal("OnImportQrTransfer", GetAttributeValue(importMenu, "Click"));

        var shareButton = Assert.Single(doc.Descendants()
            .Where(e => e.Name.LocalName == "Button" &&
                        GetAttributeValue(e, "Click") == "OnShareViaQr"));
        Assert.Equal("ToolbarShareQrButton", GetAttributeValue(shareButton, "Name"));

        var importButton = Assert.Single(doc.Descendants()
            .Where(e => e.Name.LocalName == "Button" &&
                        GetAttributeValue(e, "Click") == "OnImportQrTransfer"));
        Assert.Equal("ToolbarImportQrButton", GetAttributeValue(importButton, "Name"));
    }

    [Fact]
    public void MainWindowHandlers_UsePendingAddAndDoNotAutoStart()
    {
        var source = ReadShellSource("MainWindow.xaml.cs");

        var shareBody = ExtractMethodBody(
            source,
            "private async void OnShareViaQr(object sender, RoutedEventArgs e)",
            "private void OnImportQrTransfer(object sender, RoutedEventArgs e)");

        Assert.Contains("QrTransferExportDialog", shareBody, StringComparison.Ordinal);
        Assert.Contains("CreatePayloadJson", shareBody, StringComparison.Ordinal);
        Assert.Contains("QrTransferProtocol.Build", shareBody, StringComparison.Ordinal);
        Assert.Contains("QrTransferDisplayDialog", shareBody, StringComparison.Ordinal);
        Assert.Contains("StatusLine.Text", shareBody, StringComparison.Ordinal);

        var importBody = ExtractMethodBody(
            source,
            "private void OnImportQrTransfer(object sender, RoutedEventArgs e)",
            "private async void RunBatchUrls(");

        Assert.Contains("AddPendingRow", importBody, StringComparison.Ordinal);
        Assert.Contains("SelectedItems", importBody, StringComparison.Ordinal);
        Assert.Contains("StatusLine.Text", importBody, StringComparison.Ordinal);
        Assert.DoesNotContain(".Start(", importBody, StringComparison.Ordinal);
        Assert.DoesNotContain("Resume(", importBody, StringComparison.Ordinal);
        Assert.DoesNotContain("Enqueue(", importBody, StringComparison.Ordinal);
    }

    [Fact]
    public void QrPlaybackController_PureLogic()
    {
        Assert.Equal(1, QrPlaybackController.Next(0, 3));
        Assert.Equal(0, QrPlaybackController.Next(2, 3));
        Assert.Equal(2, QrPlaybackController.Previous(0, 3));
        Assert.Equal(1, QrPlaybackController.Previous(2, 3));

        Assert.Equal(0, QrPlaybackController.Next(0, 0));
        Assert.Equal(0, QrPlaybackController.Previous(0, -1));
        Assert.Equal("No parts", QrPlaybackController.FormatProgress(0, 0));
        Assert.Equal("No parts", QrPlaybackController.FormatProgress(2, -5));

        Assert.False(QrPlaybackController.ShouldAdvance(TimeSpan.FromMilliseconds(799), 800));
        Assert.True(QrPlaybackController.ShouldAdvance(TimeSpan.FromMilliseconds(800), 800));
        Assert.True(QrPlaybackController.ShouldAdvance(TimeSpan.FromMilliseconds(1200), 800));
        Assert.False(QrPlaybackController.ShouldAdvance(TimeSpan.FromMilliseconds(800), 0));

        Assert.Equal("Part 1 of 3", QrPlaybackController.FormatProgress(0, 3));
    }

    [Fact]
    public void QrImportPreview_PureLogic()
    {
        var payload = new DownloadTransferPayload
        {
            Items = new[]
            {
                new DownloadTransferItem
                {
                    Kind = "https",
                    Url = "https://example.com/files/ubuntu.iso",
                    NormalizedUrl = "https://example.com/files/ubuntu.iso",
                    FileName = "ubuntu.iso",
                    SafeFileName = "ubuntu.iso",
                    AuthUser = "alice",
                    AuthPass = "TEST_TOKEN_NOT_REAL",
                    IsImportable = true
                },
                new DownloadTransferItem
                {
                    Kind = "ftp",
                    Url = "ftp://example.com/files/ignored.bin",
                    FileName = "ignored.bin",
                    SafeFileName = "ignored.bin",
                    IsImportable = false,
                    ErrorCode = "ERR_UNSUPPORTED_SCHEME",
                    Reason = "Unsupported scheme"
                }
            }
        };

        var importable = QrImportPreview.Importable(payload);
        var item = Assert.Single(importable);
        Assert.Equal("ubuntu.iso", item.SafeFileName);

        var description = QrImportPreview.Describe(item);
        Assert.Contains("ubuntu.iso", description, StringComparison.Ordinal);
        Assert.DoesNotContain("TEST_TOKEN_NOT_REAL", description, StringComparison.Ordinal);
    }

    [Fact]
    public void QrExportDialog_BuildItems_ExcludesCredentialsByDefault()
    {
        var rows = new[]
        {
            new DownloadRow
            {
                Url = "https://example.com/archive-1.zip",
                TargetPath = @"C:\Downloads\archive-1.zip",
                SourceUrl = "https://example.com/downloads",
                Referrer = "https://example.com/page",
                AuthUser = "user-one",
                AuthPass = "TEST_TOKEN_NOT_REAL",
                UserAgent = "GannetTestAgent/1.0",
                BrowserCookies = new List<BrowserCookie>
                {
                    new()
                    {
                        Name = "sid",
                        Value = "TEST_COOKIE_NOT_REAL",
                        Domain = "example.com",
                        Path = "/",
                        Secure = true,
                        HttpOnly = true
                    }
                }
            },
            new DownloadRow
            {
                Url = "http://cdn.example.org/archive-2.tar.gz",
                TargetPath = @"C:\Downloads\archive-2.tar.gz",
                SourceUrl = "http://cdn.example.org/",
                Referrer = "http://cdn.example.org/releases",
                AuthUser = "user-two",
                AuthPass = "TEST_TOKEN_NOT_REAL_2",
                UserAgent = "GannetTestAgent/2.0",
                BrowserCookies = new List<BrowserCookie>
                {
                    new()
                    {
                        Name = "token",
                        Value = "TEST_COOKIE_NOT_REAL_2",
                        Domain = "cdn.example.org",
                        Path = "/"
                    }
                }
            }
        };

        var redacted = QrTransferExportDialog.BuildItems(rows, includeCredentials: false);
        Assert.Equal(2, redacted.Count);
        foreach (var item in redacted)
        {
            Assert.Null(item.AuthPass);
            Assert.Null(item.AuthUser);
            Assert.Null(item.UserAgent);
            Assert.Empty(item.Cookies);
            Assert.Contains("Authentication information not included", item.Omissions);
        }

        var included = QrTransferExportDialog.BuildItems(rows, includeCredentials: true);
        Assert.Equal(2, included.Count);
        Assert.Equal("user-one", included[0].AuthUser);
        Assert.Equal("TEST_TOKEN_NOT_REAL", included[0].AuthPass);
        Assert.Equal("GannetTestAgent/1.0", included[0].UserAgent);
        Assert.Single(included[0].Cookies);
        Assert.Equal("TEST_COOKIE_NOT_REAL", included[0].Cookies[0].Value);
        Assert.Equal("user-two", included[1].AuthUser);
        Assert.Equal("TEST_TOKEN_NOT_REAL_2", included[1].AuthPass);
        Assert.Equal("GannetTestAgent/2.0", included[1].UserAgent);
        Assert.Single(included[1].Cookies);
    }

    [Fact]
    public void QrCodeThemeColors_AlwaysUseStandardDarkOnWhite()
    {
        var darkTheme = QrThemeColors.For(darkTheme: true);
        var lightTheme = QrThemeColors.For(darkTheme: false);

        Assert.Equal(Colors.White, darkTheme.Light);
        Assert.Equal(Colors.White, lightTheme.Light);
        Assert.Equal(lightTheme.Dark, darkTheme.Dark);
        Assert.NotEqual(darkTheme.Dark, darkTheme.Light);

        // Dark modules must have low luminance regardless of theme so camera scanners can decode them.
        int darkModuleLuma = darkTheme.Dark.R + darkTheme.Dark.G + darkTheme.Dark.B;
        int lightBgLuma = darkTheme.Light.R + darkTheme.Light.G + darkTheme.Light.B;
        Assert.True(darkModuleLuma < 128);
        Assert.True(darkModuleLuma < lightBgLuma);
    }

    [Fact]
    public void QrTransferDisplayDialog_DefaultsTo12000MsAutoPlayInterval()
    {
        Exception? failure = null;
        var thread = new Thread(() =>
        {
            QrTransferDisplayDialog? dialog = null;
            try
            {
                dialog = new QrTransferDisplayDialog(Array.Empty<string>());

                var intervalCombo = FindLogicalByAutomationId<ComboBox>(dialog, "QrDisplay_Interval");
                var intervalLabel = FindLogicalByAutomationId<TextBlock>(dialog, "QrDisplay_IntervalLabel");
                var timerField = typeof(QrTransferDisplayDialog).GetField("_timer", BindingFlags.Instance | BindingFlags.NonPublic);
                Assert.NotNull(timerField);
                var timer = Assert.IsType<DispatcherTimer>(timerField.GetValue(dialog));

                Assert.Equal(new[] { 400, 800, 1500, 2500, 12000 }, intervalCombo.Items.Cast<int>().ToArray());
                Assert.Equal(12000, Assert.IsType<int>(intervalCombo.SelectedItem));
                Assert.Equal("Auto-play every 12000 ms", intervalLabel.Text);
                Assert.Equal(TimeSpan.FromMilliseconds(12000), timer.Interval);

                intervalCombo.SelectedItem = 800;
                Assert.Equal("Auto-play every 800 ms", intervalLabel.Text);
                Assert.Equal(TimeSpan.FromMilliseconds(800), timer.Interval);
            }
            catch (Exception ex)
            {
                failure = ex;
            }
            finally
            {
                dialog?.Close();
                Dispatcher.CurrentDispatcher.InvokeShutdown();
            }
        });
        thread.SetApartmentState(ApartmentState.STA);
        thread.Start();
        Assert.True(thread.Join(TimeSpan.FromSeconds(30)), "STA test timed out");
        if (failure is not null)
        {
            System.Runtime.ExceptionServices.ExceptionDispatchInfo.Capture(failure).Throw();
        }
    }

    private static T FindLogicalByAutomationId<T>(DependencyObject root, string automationId) where T : DependencyObject
    {
        var found = FindLogicalRecursive<T>(root, automationId);
        Assert.NotNull(found);
        return found;
    }

    private static T? FindLogicalRecursive<T>(DependencyObject current, string automationId) where T : DependencyObject
    {
        if (current is T typed && string.Equals(AutomationProperties.GetAutomationId(current), automationId, StringComparison.Ordinal))
        {
            return typed;
        }

        foreach (var child in LogicalTreeHelper.GetChildren(current))
        {
            if (child is DependencyObject dep)
            {
                var match = FindLogicalRecursive<T>(dep, automationId);
                if (match is not null)
                {
                    return match;
                }
            }
        }

        return null;
    }

    [Fact]
    public async Task QrExportDialog_BuildItems_ServesCompletedLocalFileOverLan()
    {
        var tempFile = Path.Combine(Path.GetTempPath(), $"gannet-qr-export-{Guid.NewGuid():N}.mp4");
        var expectedBytes = new byte[] { 0x10, 0x20, 0x30, 0x40, 0x50, 0x60, 0x70, 0x80 };
        await File.WriteAllBytesAsync(tempFile, expectedBytes);

        try
        {
            var row = new DownloadRow
            {
                Url = "https://www.youtube.com/watch?v=abc",
                StreamType = "youtube",
                State = DownloadState.Completed,
                TargetPath = tempFile,
                Referrer = "https://www.youtube.com/watch?v=abc",
                Description = "Video"
            };

            using var server = QrFileShareServer.Start(IPAddress.Loopback, "127.0.0.1");
            var items = QrTransferExportDialog.BuildItems(new[] { row }, includeCredentials: false, server);

            var item = Assert.Single(items);
            Assert.Equal("http", item.Kind);
            Assert.StartsWith(server.BaseUrl, item.Url, StringComparison.Ordinal);
            Assert.Equal(Path.GetFileName(tempFile), item.FileName);
            Assert.Equal("https://www.youtube.com/watch?v=abc", item.SourceUrl);
            Assert.Null(item.AuthUser);
            Assert.Null(item.AuthPass);
            Assert.Null(item.UserAgent);
            Assert.Empty(item.Cookies);

            using var http = new HttpClient(new SocketsHttpHandler { UseProxy = false });
            var actualBytes = await http.GetByteArrayAsync(item.Url);
            Assert.Equal(expectedBytes, actualBytes);
        }
        finally
        {
            try { File.Delete(tempFile); } catch { }
        }
    }

    [Fact]
    public void QrExportDialog_BuildItems_ExcludesLocalRowWithoutServer()
    {
        var tempFile = Path.Combine(Path.GetTempPath(), $"gannet-qr-noserver-{Guid.NewGuid():N}.mp4");
        File.WriteAllBytes(tempFile, new byte[] { 1, 2, 3, 4 });

        try
        {
            var rows = new[]
            {
                new DownloadRow
                {
                    Url = "https://www.youtube.com/watch?v=abc",
                    StreamType = "youtube",
                    State = DownloadState.Completed,
                    TargetPath = tempFile,
                    Referrer = "https://www.youtube.com/watch?v=abc",
                    Description = "Video"
                }
            };

            var items = QrTransferExportDialog.BuildItems(rows, includeCredentials: false);
            Assert.Empty(items);
        }
        finally
        {
            try { File.Delete(tempFile); } catch { }
        }
    }

    [Fact]
    public void QrExportDialog_BuildItems_LocalItemIgnoresCredentials()
    {
        var tempFile = Path.Combine(Path.GetTempPath(), $"gannet-qr-nocreds-{Guid.NewGuid():N}.mp4");
        File.WriteAllBytes(tempFile, new byte[] { 5, 6, 7, 8 });

        try
        {
            var rows = new[]
            {
                new DownloadRow
                {
                    Url = "https://www.youtube.com/watch?v=abc",
                    StreamType = "youtube",
                    State = DownloadState.Completed,
                    TargetPath = tempFile,
                    AuthUser = "user-local",
                    AuthPass = "TEST_TOKEN_NOT_REAL",
                    UserAgent = "GannetTestAgent/1.0",
                    BrowserCookies = new List<BrowserCookie>
                    {
                        new()
                        {
                            Name = "sid",
                            Value = "TEST_COOKIE_NOT_REAL",
                            Domain = "youtube.com",
                            Path = "/"
                        }
                    }
                }
            };

            using var server = QrFileShareServer.Start(IPAddress.Loopback, "127.0.0.1");
            var items = QrTransferExportDialog.BuildItems(rows, includeCredentials: true, server);

            var item = Assert.Single(items);
            Assert.Null(item.AuthUser);
            Assert.Null(item.AuthPass);
            Assert.Null(item.UserAgent);
            Assert.Empty(item.Cookies);
        }
        finally
        {
            try { File.Delete(tempFile); } catch { }
        }
    }

    [Fact]
    public void MainWindow_ShareViaQr_WiresLanFileServer()
    {
        var source = ReadShellSource("MainWindow.xaml.cs");

        var shareBody = ExtractMethodBody(
            source,
            "private async void OnShareViaQr(object sender, RoutedEventArgs e)",
            "private void OnImportQrTransfer(object sender, RoutedEventArgs e)");

        Assert.Contains("QrFileShareServer.Start", shareBody, StringComparison.Ordinal);
        Assert.Contains("CanShareRow", shareBody, StringComparison.Ordinal);
        Assert.Contains("ArmIdleShutdown", shareBody, StringComparison.Ordinal);
        Assert.Contains("QrPublicTunnel.StartAsync", shareBody, StringComparison.Ordinal);
        Assert.Contains("QrTunnelProgressDialog", shareBody, StringComparison.Ordinal);
        Assert.Contains("AttachTunnel", shareBody, StringComparison.Ordinal);

        int gateIndex = shareBody.IndexOf("rows.Any(QrFileShareServer.CanShareRow)", StringComparison.Ordinal);
        int tunnelIndex = shareBody.IndexOf("QrPublicTunnel.StartAsync", StringComparison.Ordinal);
        Assert.True(gateIndex >= 0 && tunnelIndex > gateIndex);

        var closedBody = ExtractMethodBody(
            source,
            "protected override void OnClosed(EventArgs e)",
            "private void OnWindowStateChanged");

        Assert.Contains("_qrFileShareServer?.Dispose()", closedBody, StringComparison.Ordinal);
    }

    [Fact]
    public void QrExportDialog_BuildItems_UsesHttpsKindForPublicServer()
    {
        var tempFile = Path.Combine(Path.GetTempPath(), $"gannet-qr-public-{Guid.NewGuid():N}.mp4");
        File.WriteAllBytes(tempFile, new byte[] { 1, 2, 3, 4 });

        try
        {
            var row = new DownloadRow
            {
                Url = "https://www.youtube.com/watch?v=abc",
                StreamType = "youtube",
                State = DownloadState.Completed,
                TargetPath = tempFile,
                Referrer = "https://www.youtube.com/watch?v=abc",
                Description = "Video"
            };

            using var server = QrFileShareServer.Start(IPAddress.Loopback, "127.0.0.1");
            server.SetPublicBaseUrl("https://demo.free.pinggy.net");

            var items = QrTransferExportDialog.BuildItems(new[] { row }, includeCredentials: false, server);
            var item = Assert.Single(items);
            Assert.Equal("https", item.Kind);
            Assert.StartsWith("https://demo.free.pinggy.net/", item.Url, StringComparison.Ordinal);
            Assert.Contains(item.Omissions, o => o.Contains("temporary public link", StringComparison.Ordinal));
        }
        finally
        {
            try { File.Delete(tempFile); } catch { }
        }
    }

    [Fact]
    public void QrTransferExportDialog_Source_HasPublicTunnelNotice()
    {
        var source = ReadShellSource("QrTransferExportDialog.cs");

        Assert.Contains("pinggy.io", source, StringComparison.Ordinal);
        Assert.Contains("public IP", source, StringComparison.Ordinal);
        Assert.Contains("60 minutes", source, StringComparison.Ordinal);
        Assert.Contains("IsPublic", source, StringComparison.Ordinal);
        Assert.Contains("tunnelWarning", source, StringComparison.Ordinal);
    }

    [Fact]
    public void QrTunnelProgressDialog_Source_HasCancelAndAutomationIds()
    {
        var source = ReadShellSource("QrTunnelProgressDialog.cs");

        Assert.Contains("CancelRequested", source, StringComparison.Ordinal);
        Assert.Contains("CancellationTokenSource", source, StringComparison.Ordinal);
        Assert.Contains("QrTunnel_Cancel", source, StringComparison.Ordinal);
        Assert.Contains("QrTunnel_Status", source, StringComparison.Ordinal);
        Assert.Contains("IsIndeterminate", source, StringComparison.Ordinal);
        Assert.Contains("Track(", source, StringComparison.Ordinal);
    }
}
