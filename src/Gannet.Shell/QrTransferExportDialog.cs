using System.IO;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Media;
using Gannet.Core.QrTransfer;

namespace Gannet.Shell;

/// <summary>
/// Confirmation and privacy-opt-in dialog for exporting selected HTTP/HTTPS downloads via multi-QR transfer.
/// </summary>
internal sealed class QrTransferExportDialog : Window
{
    private const int MaxListedNames = 8;

    private readonly IReadOnlyList<DownloadRow> _rows;
    private readonly QrFileShareServer? _fileServer;
    private readonly string _tunnelWarning;
    private readonly int _localShareCount;
    private readonly CheckBox _includeBox;
    private readonly CheckBox _encryptBox;
    private readonly PasswordBox _passBox;
    private readonly Button _continueButton;

    public QrTransferExportDialog(
        IReadOnlyList<DownloadRow> rows,
        QrFileShareServer? fileServer = null,
        string? tunnelWarning = null)
    {
        _rows = rows ?? Array.Empty<DownloadRow>();
        _fileServer = fileServer;
        _tunnelWarning = FirstLine(tunnelWarning);
        _localShareCount = CountLocalShares(_rows, _fileServer);

        Title = "Share downloads by QR";
        AutomationProperties.SetAutomationId(this, "QrTransferExportDialog");
        AutomationProperties.SetName(this, "Share downloads by QR");

        Width = 520;
        SizeToContent = SizeToContent.Height;
        WindowStartupLocation = WindowStartupLocation.CenterOwner;
        ResizeMode = ResizeMode.NoResize;
        ShowInTaskbar = false;

        Brush canvasBrush = ThemeManager.GetBrush("ModalCanvasBrush");
        Background = ReferenceEquals(canvasBrush, Brushes.Gray)
            ? new SolidColorBrush(Color.FromRgb(0x14, 0x16, 0x1A))
            : canvasBrush;
        Foreground = ThemeManager.GetBrush("TextPrimaryBrush");

        SourceInitialized += (_, _) => ThemeManager.ApplyWindowChrome(this, ThemeManager.CurrentTheme);

        Items = BuildItems(_rows, includeCredentials: false, _fileServer);
        Unsupported = CollectUnsupportedNames(_rows, _fileServer);

        var fileNames = Items.Select(i => i.FileName).ToList();
        var filesBlock = new TextBlock
        {
            Text = fileNames.Count > 0
                ? $"Selected for QR export ({fileNames.Count}): {FormatNameList(fileNames)}"
                : "No shareable downloads are selected.",
            TextWrapping = TextWrapping.Wrap
        };
        AutomationProperties.SetAutomationId(filesBlock, "QrExport_Files");
        AutomationProperties.SetName(filesBlock, "Selected files");

        var warningBlock = new TextBlock
        {
            Text = "QR codes can be photographed. Authentication, cookies and User-Agent are NOT included unless you opt in. Unencrypted transfers are not secure.",
            TextWrapping = TextWrapping.Wrap,
            Margin = new Thickness(0, 12, 0, 0)
        };
        AutomationProperties.SetAutomationId(warningBlock, "QrExport_Warning");
        AutomationProperties.SetName(warningBlock, "Security warning");

        string localShareText = string.Empty;
        if (_localShareCount > 0 && _fileServer is not null)
        {
            string authority = new Uri(_fileServer.BaseUrl).GetLeftPart(UriPartial.Authority);
            if (_fileServer.IsPublic)
            {
                localShareText = $"Files are served through a temporary public link at {authority} while Gannet is open. Anyone with the QR code can download them until you close Gannet. The link expires after at most 60 minutes and exposes this PC's public IP address (relayed by pinggy.io).";
            }
            else if (!string.IsNullOrEmpty(_tunnelWarning))
            {
                localShareText = $"Public download link unavailable: {_tunnelWarning} Files are served from this PC at {authority} over your local network instead. Keep Gannet open and connect the phone to the same Wi-Fi network.";
            }
            else
            {
                localShareText = $"Files are served from this PC at {authority} over your local network. Keep Gannet open and connect the phone to the same Wi-Fi network.";
            }
        }
        var localShareBlock = new TextBlock
        {
            Text = localShareText,
            TextWrapping = TextWrapping.Wrap,
            Margin = new Thickness(0, 10, 0, 0),
            Visibility = _localShareCount > 0 ? Visibility.Visible : Visibility.Collapsed
        };
        AutomationProperties.SetAutomationId(localShareBlock, "QrExport_LocalShare");
        AutomationProperties.SetName(localShareBlock, "Local network file sharing notice");

        _includeBox = new CheckBox
        {
            Content = "Include authentication, cookies and User-Agent",
            IsChecked = false,
            Margin = new Thickness(0, 12, 0, 0)
        };
        AutomationProperties.SetAutomationId(_includeBox, "QrExport_IncludeCredentials");
        AutomationProperties.SetName(_includeBox, "Include authentication, cookies and User-Agent");

        _encryptBox = new CheckBox
        {
            Content = "Protect with a passphrase",
            IsChecked = false,
            Margin = new Thickness(0, 10, 0, 0)
        };
        AutomationProperties.SetAutomationId(_encryptBox, "QrExport_Encrypt");
        AutomationProperties.SetName(_encryptBox, "Protect with a passphrase");

        _passBox = new PasswordBox
        {
            IsEnabled = false,
            Margin = new Thickness(0, 6, 0, 0),
            Padding = new Thickness(8, 5, 8, 5)
        };
        AutomationProperties.SetAutomationId(_passBox, "QrExport_Passphrase");
        AutomationProperties.SetName(_passBox, "Passphrase");

        var omissionsBlock = new TextBlock
        {
            Text = _localShareCount > 0
                ? "Not transferred: proxy profiles, torrent/magnet state, arbitrary HTTP headers, local save paths."
                : "Not transferred: proxy profiles, torrent/magnet state, arbitrary HTTP headers, downloaded file contents, local save paths.",
            TextWrapping = TextWrapping.Wrap,
            Margin = new Thickness(0, 12, 0, 0)
        };
        AutomationProperties.SetAutomationId(omissionsBlock, "QrExport_Omissions");
        AutomationProperties.SetName(omissionsBlock, "Omitted data notice");

        var unsupportedBlock = new TextBlock
        {
            Text = Unsupported.Count > 0
                ? $"Excluded unsupported items ({Unsupported.Count}): {FormatNameList(Unsupported)}"
                : "",
            TextWrapping = TextWrapping.Wrap,
            Margin = new Thickness(0, 10, 0, 0),
            Visibility = Unsupported.Count > 0 ? Visibility.Visible : Visibility.Collapsed
        };
        AutomationProperties.SetAutomationId(unsupportedBlock, "QrExport_Unsupported");
        AutomationProperties.SetName(unsupportedBlock, "Unsupported items");

        var cancelButton = new Button
        {
            Content = "Cancel",
            IsCancel = true,
            MinWidth = 84,
            Padding = new Thickness(14, 6, 14, 6),
            Margin = new Thickness(0, 0, 8, 0)
        };
        AutomationProperties.SetAutomationId(cancelButton, "QrExport_Cancel");
        AutomationProperties.SetName(cancelButton, "Cancel");
        DialogButtonStyles.TryApply(this, cancelButton, "DialogSecondaryButtonStyle");

        _continueButton = new Button
        {
            Content = "Continue",
            MinWidth = 84,
            Padding = new Thickness(14, 6, 14, 6)
        };
        AutomationProperties.SetAutomationId(_continueButton, "QrExport_Continue");
        AutomationProperties.SetName(_continueButton, "Continue");
        DialogButtonStyles.TryApply(this, _continueButton, "DialogPrimaryButtonStyle");
        _continueButton.Click += (_, _) => { DialogResult = true; };

        var buttonRow = new StackPanel
        {
            Orientation = Orientation.Horizontal,
            HorizontalAlignment = HorizontalAlignment.Right,
            Margin = new Thickness(0, 18, 0, 0)
        };
        buttonRow.Children.Add(cancelButton);
        buttonRow.Children.Add(_continueButton);

        var root = new StackPanel { Margin = new Thickness(20) };
        root.Children.Add(filesBlock);
        root.Children.Add(warningBlock);
        root.Children.Add(localShareBlock);
        root.Children.Add(_includeBox);
        root.Children.Add(_encryptBox);
        root.Children.Add(_passBox);
        root.Children.Add(omissionsBlock);
        root.Children.Add(unsupportedBlock);
        root.Children.Add(buttonRow);
        CodeDialogFrame.Apply(this, root);

        _includeBox.Checked += (_, _) => RefreshItemsAndButtons();
        _includeBox.Unchecked += (_, _) => RefreshItemsAndButtons();
        _encryptBox.Checked += (_, _) => SyncEncryptionState();
        _encryptBox.Unchecked += (_, _) => SyncEncryptionState();
        _passBox.PasswordChanged += (_, _) => UpdateContinueState();

        UpdateContinueState();
    }

    public bool IncludeCredentials => _includeBox.IsChecked == true;
    public string? Passphrase => _encryptBox.IsChecked == true && !string.IsNullOrEmpty(_passBox.Password)
        ? _passBox.Password
        : null;
    public IReadOnlyList<DownloadTransferItem> Items { get; private set; }
    public IReadOnlyList<string> Unsupported { get; }

    public static IReadOnlyList<DownloadTransferItem> BuildItems(
        IReadOnlyList<DownloadRow> rows,
        bool includeCredentials,
        QrFileShareServer? fileServer = null)
    {
        if (rows is null || rows.Count == 0)
        {
            return Array.Empty<DownloadTransferItem>();
        }

        var result = new List<DownloadTransferItem>();
        foreach (DownloadRow row in rows)
        {
            if (row is null)
            {
                continue;
            }

            if (TryGetSupportedScheme(row, out string scheme))
            {
                IReadOnlyList<DownloadTransferCookie> cookies = includeCredentials
                    ? MapCookies(row.BrowserCookies)
                    : Array.Empty<DownloadTransferCookie>();

                string? userAgent = includeCredentials && !string.IsNullOrEmpty(row.UserAgent) ? row.UserAgent : null;
                string? authUser = includeCredentials && !string.IsNullOrEmpty(row.AuthUser) ? row.AuthUser : null;
                string? authPass = includeCredentials && !string.IsNullOrEmpty(row.AuthPass) ? row.AuthPass : null;
                bool hasSensitive = includeCredentials &&
                                    (userAgent is not null || authUser is not null || authPass is not null || cookies.Count > 0);

                result.Add(new DownloadTransferItem
                {
                    Kind = scheme,
                    Url = row.Url,
                    FileName = ResolveFileName(row),
                    SourceUrl = string.IsNullOrWhiteSpace(row.SourceUrl) ? null : row.SourceUrl,
                    Referrer = string.IsNullOrWhiteSpace(row.Referrer) ? null : row.Referrer,
                    Category = string.IsNullOrWhiteSpace(row.Category) ? null : row.Category,
                    Connections = row.Connections > 0 ? row.Connections : null,
                    ExpectedSha256 = string.IsNullOrWhiteSpace(row.ExpectedSha256) ? null : row.ExpectedSha256,
                    Description = string.IsNullOrWhiteSpace(row.Description) ? null : row.Description,
                    UserAgent = userAgent,
                    AuthUser = authUser,
                    AuthPass = authPass,
                    Cookies = cookies,
                    HasSensitiveData = hasSensitive,
                    Omissions = includeCredentials
                        ? Array.Empty<string>()
                        : new[] { "Authentication information not included" }
                });
                continue;
            }

            if (fileServer is not null && QrFileShareServer.CanShareRow(row))
            {
                string fileName = ResolveFileName(row);
                string localUrl;
                try
                {
                    localUrl = fileServer.RegisterFile(row.TargetPath, fileName);
                }
                catch (Exception ex) when (ex is IOException or ArgumentException or UnauthorizedAccessException or ObjectDisposedException)
                {
                    continue;
                }

                result.Add(new DownloadTransferItem
                {
                    Kind = localUrl.StartsWith("https://", StringComparison.OrdinalIgnoreCase) ? "https" : "http",
                    Url = localUrl,
                    FileName = fileName,
                    SourceUrl = ResolveLocalSourceUrl(row),
                    Category = string.IsNullOrWhiteSpace(row.Category) ? null : row.Category,
                    Connections = row.Connections > 0 ? row.Connections : null,
                    ExpectedSha256 = string.IsNullOrWhiteSpace(row.ExpectedSha256) ? null : row.ExpectedSha256,
                    Description = string.IsNullOrWhiteSpace(row.Description) ? null : row.Description,
                    UserAgent = null,
                    AuthUser = null,
                    AuthPass = null,
                    Cookies = Array.Empty<DownloadTransferCookie>(),
                    HasSensitiveData = false,
                    Omissions = new[]
                    {
                        fileServer.IsPublic
                            ? "File served from this PC through a temporary public link"
                            : "File served from this PC over the local network"
                    }
                });
            }
        }

        return result.AsReadOnly();
    }

    private void RefreshItemsAndButtons()
    {
        Items = BuildItems(_rows, IncludeCredentials, _fileServer);
        UpdateContinueState();
    }

    private void SyncEncryptionState()
    {
        _passBox.IsEnabled = _encryptBox.IsChecked == true;
        UpdateContinueState();
    }

    private void UpdateContinueState()
    {
        bool needsPassphrase = _encryptBox.IsChecked == true && string.IsNullOrEmpty(_passBox.Password);
        _continueButton.IsEnabled = Items.Count > 0 && !needsPassphrase;
    }

    internal static string FirstLine(string? text)
    {
        if (string.IsNullOrWhiteSpace(text))
        {
            return string.Empty;
        }

        string trimmed = text.Trim();
        int lineEnd = trimmed.IndexOfAny(['\r', '\n']);
        string firstLine = lineEnd >= 0 ? trimmed[..lineEnd].TrimEnd() : trimmed;
        return firstLine.Length <= 200 ? firstLine : firstLine[..200];
    }

    private static bool TryGetSupportedScheme(DownloadRow row, out string scheme)
    {
        scheme = "";
        if (!string.IsNullOrWhiteSpace(row.StreamType))
        {
            return false;
        }

        if (string.IsNullOrWhiteSpace(row.Url))
        {
            return false;
        }

        if (row.Url.StartsWith("https://", StringComparison.OrdinalIgnoreCase))
        {
            scheme = "https";
            return true;
        }

        if (row.Url.StartsWith("http://", StringComparison.OrdinalIgnoreCase))
        {
            scheme = "http";
            return true;
        }

        return false;
    }

    private static int CountLocalShares(IReadOnlyList<DownloadRow> rows, QrFileShareServer? fileServer)
    {
        if (fileServer is null || rows is null || rows.Count == 0)
        {
            return 0;
        }

        int count = 0;
        foreach (DownloadRow row in rows)
        {
            if (row is not null && !TryGetSupportedScheme(row, out _) && QrFileShareServer.CanShareRow(row))
            {
                count++;
            }
        }

        return count;
    }

    private static string? ResolveLocalSourceUrl(DownloadRow row)
    {
        if (IsHttpOrHttpsUrl(row.SourceUrl))
        {
            return row.SourceUrl;
        }

        if (IsHttpOrHttpsUrl(row.Referrer))
        {
            return row.Referrer;
        }

        if (IsHttpOrHttpsUrl(row.Url))
        {
            return row.Url;
        }

        return null;
    }

    private static bool IsHttpOrHttpsUrl(string? url) =>
        !string.IsNullOrWhiteSpace(url) &&
        (url.StartsWith("http://", StringComparison.OrdinalIgnoreCase) ||
         url.StartsWith("https://", StringComparison.OrdinalIgnoreCase));

    private static IReadOnlyList<string> CollectUnsupportedNames(
        IReadOnlyList<DownloadRow> rows,
        QrFileShareServer? fileServer = null)
    {
        var names = new List<string>();
        foreach (DownloadRow row in rows)
        {
            if (row is null || TryGetSupportedScheme(row, out _))
            {
                continue;
            }

            if (fileServer is not null && QrFileShareServer.CanShareRow(row))
            {
                continue;
            }

            names.Add(ResolveFileName(row));
        }

        return names.AsReadOnly();
    }

    private static string ResolveFileName(DownloadRow row)
    {
        string? name = string.IsNullOrWhiteSpace(row.TargetPath)
            ? null
            : Path.GetFileName(row.TargetPath);
        return string.IsNullOrWhiteSpace(name) ? "download" : name;
    }

    private static string FormatNameList(IReadOnlyList<string> names)
    {
        if (names.Count <= MaxListedNames)
        {
            return string.Join(", ", names);
        }

        int remaining = names.Count - MaxListedNames;
        return $"{string.Join(", ", names.Take(MaxListedNames))} and {remaining} more";
    }

    private static IReadOnlyList<DownloadTransferCookie> MapCookies(IReadOnlyList<BrowserCookie>? cookies)
    {
        if (cookies is null || cookies.Count == 0)
        {
            return Array.Empty<DownloadTransferCookie>();
        }

        var mapped = new List<DownloadTransferCookie>(cookies.Count);
        foreach (BrowserCookie cookie in cookies)
        {
            if (cookie is null)
            {
                continue;
            }

            mapped.Add(new DownloadTransferCookie
            {
                Name = cookie.Name ?? "",
                Value = cookie.Value ?? "",
                Domain = cookie.Domain ?? "",
                Path = string.IsNullOrEmpty(cookie.Path) ? "/" : cookie.Path,
                Secure = cookie.Secure,
                HttpOnly = cookie.HttpOnly,
                ExpirationDate = cookie.ExpirationDate
            });
        }

        return mapped.AsReadOnly();
    }
}
