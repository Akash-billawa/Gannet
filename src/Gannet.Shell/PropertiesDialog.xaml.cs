using System.ComponentModel;
using System.Diagnostics;
using System.Globalization;
using System.IO;
using System.Security.Cryptography;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Input;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Media.Animation;
using System.Windows.Threading;
using Gannet.Core.Engine;
using Gannet.Shell.Services;

namespace Gannet.Shell;

public partial class PropertiesDialog : Window
{
    internal enum RenameError
    {
        None,
        Empty,
        InvalidChars,
        TrailingDotOrSpace,
        ReservedName,
        ExtensionChanged,
        Conflict
    }

    internal enum PrimaryAction
    {
        None,
        OpenFile,
        Locate,
        Pause,
        Resume,
        StartNow,
        Retry,
        SignIn
    }

    internal enum FooterMode
    {
        CloseOnly,
        CancelSave
    }

    internal enum DisplayStatus
    {
        Completed,
        FileMissing,
        SigninRequired,
        Failed,
        Downloading,
        Paused,
        Queued,
        Seeding,
        Stalled,
        Cancelled
    }

    internal enum FriendlyErrorKind
    {
        NeedsPassword,
        Refused403,
        Stalled,
        NotFound404,
        CantReach,
        Generic
    }

    internal sealed record PropertiesSnapshot(
        string FileName,
        string Category,
        string Notes,
        string Url,
        string AuthUser,
        string AuthPass);

    private sealed record TorrentFileDisplayItem(string Path, string SizeText);

    private static readonly HashSet<string> ReservedWindowsNames = new(StringComparer.OrdinalIgnoreCase)
    {
        "CON", "PRN", "AUX", "NUL",
        "COM1", "COM2", "COM3", "COM4", "COM5", "COM6", "COM7", "COM8", "COM9",
        "LPT1", "LPT2", "LPT3", "LPT4", "LPT5", "LPT6", "LPT7", "LPT8", "LPT9"
    };

    private readonly DownloadRow _row;
    private readonly string _savedPath;
    private readonly string _initialCategory;
    private readonly PropertiesSnapshot _initialSnapshot;
    private readonly DispatcherTimer _liveTimer;

    private bool _initializing = true;
    private bool _identityLocked;
    private bool _authTouched;
    private bool _isRenaming;
    private bool _errorDetailsExpanded;
    private bool _loginDetailsExpanded;
    private bool _isLoginNeededPresentation;
    private bool _confirmedDiscard;
    private bool _clampingIntoView;
    private string _pendingFileName;
    private string _stateDetailText = "";
    private string _computedSha256 = "";
    private CancellationTokenSource? _hashCts;
    private Storyboard? _hashSpinnerStoryboard;
    private bool _hashSpinnerRunning;
    private bool _isCalculatingHash;
    private bool _moreActionsMenuOffsetPending;

    public PropertiesDialog(DownloadRow row, AppSettings? settings = null)
    {
        ArgumentNullException.ThrowIfNull(row);
        _row = row;
        _savedPath = row.TargetPath ?? "";
        _pendingFileName = row.FileNameText ?? "";

        InitializeComponent();

        MaxHeight = ComputeMaxHeight(SystemParameters.WorkArea.Height);

        _liveTimer = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(500) };
        _liveTimer.Tick += (_, _) =>
        {
            RefreshState();
            if (_row.State is not (DownloadState.Running or DownloadState.Probing))
            {
                _liveTimer.Stop();
            }
        };

        UrlBox.Text = row.Url ?? "";
        DescriptionBox.Text = row.Description ?? "";
        AuthUserBox.Text = row.AuthUser ?? "";
        AuthPassBox.Password = row.AuthPass ?? "";

        AddressHintText.Text = "Changing the address restarts the transfer.";
        if (Strings.IsReady)
        {
            AddressHintText.Text = Strings.GetOr("properties-note-address-restarts", AddressHintText.Text);
        }
        CopyPathButton.ToolTip = Strings.GetOr("copy-path", "Copy path");
        CopyUrlButton.ToolTip = Strings.GetOr("copy-link", "Copy link");
        AddressCopyButton.ToolTip = Strings.GetOr("copy-link", "Copy link");
        CopySha256Button.ToolTip = Strings.GetOr("copy-sha256", "Copy SHA-256");
        CopyItemIdButton.ToolTip = Strings.GetOr("copy-item-id", "Copy item ID");
        CategoryHintText.Text = Strings.GetOr("category-doesnt-move-file", "Doesn't move the file");

        _initialCategory = PopulateCategories();
        TechnicalExpander.IsExpanded = settings?.PropertiesTechnicalDetailsExpanded ?? false;

        if (!string.IsNullOrWhiteSpace(row.ExpectedSha256))
        {
            VerifyHashBox.Text = row.ExpectedSha256.Trim();
        }

        LocationText.ToolTip = _savedPath;
        LocationText.SizeChanged += (_, _) => UpdateLocationElision();
        TechUrlText.SizeChanged += (_, _) => UpdateTechnicalUrlElision();

        AuthUserBox.TextChanged += (_, _) =>
        {
            if (_initializing) return;
            _authTouched = true;
            UpdateDirtyAndFooter();
        };
        AuthPassBox.PasswordChanged += (_, _) =>
        {
            if (_initializing) return;
            _authTouched = true;
            UpdateDirtyAndFooter();
        };
        UrlBox.TextChanged += (_, _) =>
        {
            if (_initializing) return;
            UpdateAddressValidationAndAuth();
            UpdateDirtyAndFooter();
        };
        CategoryBox.SelectionChanged += (_, _) =>
        {
            if (_initializing) return;
            UpdateCategoryHintVisibility();
            UpdateDirtyAndFooter();
        };
        DescriptionBox.TextChanged += (_, _) =>
        {
            UpdateNotesPlaceholder();
            if (_initializing) return;
            UpdateDirtyAndFooter();
        };
        DescriptionBox.GotFocus += (_, _) => UpdateNotesPlaceholder();
        DescriptionBox.LostFocus += (_, _) => UpdateNotesPlaceholder();
        VerifyHashBox.TextChanged += (_, _) => UpdateHashVerification();
        VerifyHashBox.GotFocus += (_, _) => UpdateVerifyHashPlaceholder();
        VerifyHashBox.LostFocus += (_, _) => UpdateVerifyHashPlaceholder();

        RefreshState();

        _initialSnapshot = new PropertiesSnapshot(
            _pendingFileName,
            Category,
            DescriptionBox.Text.Trim(),
            (row.Url ?? "").Trim(),
            AuthUser,
            AuthPass);

        _initializing = false;

        UpdateNotesPlaceholder();
        UpdateVerifyHashPlaceholder();
        UpdateHashVerification();
        UpdateDirtyAndFooter();

        if (_row.State is DownloadState.Running or DownloadState.Probing)
        {
            _liveTimer.Start();
        }
    }

    public string Url => UrlBox.Text.Trim();
    public string Description => DescriptionBox.Text.Trim();
    public string SavePath => _savedPath;
    public bool AuthEdited => _authTouched;
    public string AuthUser => IsAuthPanelActive() ? AuthUserBox.Text.Trim() : _row.AuthUser;
    public string AuthPass => IsAuthPanelActive() ? AuthPassBox.Password : _row.AuthPass;
    public string Category => (CategoryBox.SelectedItem as string) ?? _row.Category ?? CategoryTaxonomy.General.Name;
    public string PendingFileName => _pendingFileName;
    public bool TechnicalDetailsExpanded => TechnicalExpander.IsExpanded;

    public string StateDetailText
    {
        get => _stateDetailText;
        set
        {
            _stateDetailText = value ?? "";
            if (!_initializing)
            {
                RefreshState();
            }
        }
    }

    public Action? PauseRequested { get; set; }
    public Action? ResumeRequested { get; set; }
    public Action? RetryRequested { get; set; }
    public Action? StartNowRequested { get; set; }
    public Action? LocateRequested { get; set; }
    public Action? DownloadAgainRequested { get; set; }
    public Action? MoveToRequested { get; set; }
    public Action? RemoveRequested { get; set; }
    public Action? DeleteFileRequested { get; set; }

    internal static RenameError ValidateRename(string? newName, string currentName, Func<string, bool> existsInDirectory)
    {
        var trimmed = (newName ?? string.Empty).Trim();
        if (trimmed.Length == 0)
        {
            return RenameError.Empty;
        }

        if (trimmed.IndexOfAny(Path.GetInvalidFileNameChars()) >= 0
            || trimmed.Contains('/')
            || trimmed.Contains('\\')
            || trimmed.Contains(':'))
        {
            return RenameError.InvalidChars;
        }

        if (trimmed.EndsWith('.') || trimmed.EndsWith(' '))
        {
            return RenameError.TrailingDotOrSpace;
        }

        var firstDot = trimmed.IndexOf('.');
        var baseName = (firstDot >= 0 ? trimmed[..firstDot] : trimmed).TrimEnd();
        if (ReservedWindowsNames.Contains(baseName))
        {
            return RenameError.ReservedName;
        }

        var currentExt = Path.GetExtension((currentName ?? string.Empty).Trim());
        var newExt = Path.GetExtension(trimmed);
        if (!string.Equals(newExt, currentExt, StringComparison.OrdinalIgnoreCase))
        {
            return RenameError.ExtensionChanged;
        }

        var currentTrimmed = (currentName ?? string.Empty).Trim();
        if (!string.Equals(trimmed, currentTrimmed, StringComparison.OrdinalIgnoreCase)
            && existsInDirectory(trimmed))
        {
            return RenameError.Conflict;
        }

        return RenameError.None;
    }

    internal static bool IsNonRedownloadableSource(string? url)
    {
        if (string.IsNullOrWhiteSpace(url)) return false;
        var trimmed = url.Trim();
        if (!Uri.TryCreate(trimmed, UriKind.Absolute, out var uri))
        {
            return trimmed.StartsWith("blob:", StringComparison.OrdinalIgnoreCase)
                || trimmed.StartsWith("data:", StringComparison.OrdinalIgnoreCase)
                || trimmed.StartsWith("file:", StringComparison.OrdinalIgnoreCase);
        }

        return uri.Scheme.Equals("blob", StringComparison.OrdinalIgnoreCase)
            || uri.Scheme.Equals("data", StringComparison.OrdinalIgnoreCase)
            || uri.Scheme.Equals("file", StringComparison.OrdinalIgnoreCase);
    }

    internal static bool IsMissingFile(string? targetPath, DownloadState state, Func<string, bool> exists)
    {
        if (state != DownloadState.Completed || string.IsNullOrWhiteSpace(targetPath))
        {
            return false;
        }

        return !exists(targetPath);
    }

    internal static bool IsLoginNeeded(DownloadState state, string? errorText)
    {
        if (state != DownloadState.Error || string.IsNullOrWhiteSpace(errorText))
        {
            return false;
        }

        return errorText.Contains("401", StringComparison.Ordinal)
            || errorText.Contains("403", StringComparison.Ordinal)
            || errorText.Contains("407", StringComparison.Ordinal)
            || errorText.Contains("unauthorized", StringComparison.OrdinalIgnoreCase)
            || errorText.Contains("authentication", StringComparison.OrdinalIgnoreCase)
            || errorText.Contains("sign-in", StringComparison.OrdinalIgnoreCase)
            || errorText.Contains("sign in", StringComparison.OrdinalIgnoreCase);
    }

    internal static PrimaryAction PrimaryActionFor(DownloadState state, bool isTorrent, bool isMissing, bool isLoginNeeded)
    {
        _ = isTorrent;
        return state switch
        {
            DownloadState.Completed => isMissing ? PrimaryAction.Locate : PrimaryAction.OpenFile,
            DownloadState.Running or DownloadState.Probing => PrimaryAction.Pause,
            DownloadState.Paused or DownloadState.Cancelled => PrimaryAction.Resume,
            DownloadState.Queued => PrimaryAction.StartNow,
            DownloadState.Error => isLoginNeeded ? PrimaryAction.SignIn : PrimaryAction.Retry,
            DownloadState.Stalled => PrimaryAction.Retry,
            DownloadState.Seeding => PrimaryAction.None,
            _ => PrimaryAction.None
        };
    }

    internal static bool IsDirty(PropertiesSnapshot a, PropertiesSnapshot b) =>
        !string.Equals(a.FileName, b.FileName, StringComparison.Ordinal)
        || !string.Equals(a.Category, b.Category, StringComparison.Ordinal)
        || !string.Equals(a.Notes, b.Notes, StringComparison.Ordinal)
        || !string.Equals(a.Url, b.Url, StringComparison.OrdinalIgnoreCase)
        || !string.Equals(a.AuthUser, b.AuthUser, StringComparison.Ordinal)
        || !string.Equals(a.AuthPass, b.AuthPass, StringComparison.Ordinal);

    internal static string? SourceDomainFor(string? url)
    {
        if (string.IsNullOrWhiteSpace(url) || IsNonRedownloadableSource(url))
        {
            return null;
        }

        if (!Uri.TryCreate(url.Trim(), UriKind.Absolute, out var uri))
        {
            return null;
        }

        return string.IsNullOrWhiteSpace(uri.Host) ? null : uri.Host;
    }

    internal static DisplayStatus DisplayStatusFor(DownloadState state, bool isMissing, bool isLoginNeeded)
    {
        if (isMissing) return DisplayStatus.FileMissing;
        if (isLoginNeeded) return DisplayStatus.SigninRequired;
        return state switch
        {
            DownloadState.Completed => DisplayStatus.Completed,
            DownloadState.Error => DisplayStatus.Failed,
            DownloadState.Running or DownloadState.Probing => DisplayStatus.Downloading,
            DownloadState.Paused => DisplayStatus.Paused,
            DownloadState.Queued => DisplayStatus.Queued,
            DownloadState.Seeding => DisplayStatus.Seeding,
            DownloadState.Stalled => DisplayStatus.Stalled,
            DownloadState.Cancelled => DisplayStatus.Cancelled,
            _ => DisplayStatus.Failed
        };
    }

    internal static string? HeaderSizePart(long total, long downloaded, string? sizeText) =>
        (total > 0 || downloaded > 0) && !string.IsNullOrWhiteSpace(sizeText)
            ? sizeText
            : null;

    internal static FriendlyErrorKind ClassifyError(string? errorText, DownloadState state, bool isLoginNeeded)
    {
        _ = state;
        if (isLoginNeeded) return FriendlyErrorKind.NeedsPassword;
        if (!string.IsNullOrWhiteSpace(errorText))
        {
            if (errorText.Contains("403", StringComparison.Ordinal))
                return FriendlyErrorKind.Refused403;
            if (errorText.Contains("stalled", StringComparison.OrdinalIgnoreCase)
                || errorText.Contains("no data", StringComparison.OrdinalIgnoreCase))
                return FriendlyErrorKind.Stalled;
            if (errorText.Contains("404", StringComparison.Ordinal)
                || errorText.Contains("not found", StringComparison.OrdinalIgnoreCase))
                return FriendlyErrorKind.NotFound404;
            if (IsNetworkErrorDiagnostic(errorText))
                return FriendlyErrorKind.CantReach;
        }
        return FriendlyErrorKind.Generic;
    }

    internal static string FormatTimestampShort(DateTime utc, CultureInfo? culture = null) =>
        utc.ToLocalTime().ToString("dd MMM, HH:mm", culture ?? CultureInfo.CurrentCulture);

    internal static string FormatTimestampFull(DateTime utc, CultureInfo? culture = null) =>
        utc.ToLocalTime().ToString("dd MMM yyyy, HH:mm", culture ?? CultureInfo.CurrentCulture);

    internal static double ComputeMaxHeight(double workHeight) =>
        Math.Max(280, workHeight - 16);

    internal static FooterMode FooterModeFor(bool dirty, bool isLoginNeeded) =>
        isLoginNeeded ? FooterMode.CloseOnly : dirty ? FooterMode.CancelSave : FooterMode.CloseOnly;

    internal static string LocationDisplayPath(string? savedPath, DownloadState state, Func<string, bool> fileExists)
    {
        if (string.IsNullOrWhiteSpace(savedPath)) return "";
        if (state is DownloadState.Completed or DownloadState.Seeding || fileExists(savedPath))
        {
            return savedPath;
        }

        var dir = Path.GetDirectoryName(savedPath);
        return string.IsNullOrWhiteSpace(dir) ? savedPath : dir;
    }

    internal static string ElidePathSegments(string? path, double availWidth, Func<string, double> measure)
    {
        if (string.IsNullOrWhiteSpace(path)) return "";
        if (availWidth > 0 && measure(path) <= availWidth) return path;

        string root;
        string[] remaining;
        if (path.StartsWith(@"\\", StringComparison.Ordinal))
        {
            var parts = path[2..].Split('\\', StringSplitOptions.RemoveEmptyEntries);
            if (parts.Length < 3)
            {
                return FileInfoDialog.MiddleElideByWidth(path, availWidth, measure);
            }

            root = $@"\\{parts[0]}\{parts[1]}";
            remaining = parts[2..];
        }
        else if (path.StartsWith('\\'))
        {
            var parts = path.Split('\\', StringSplitOptions.RemoveEmptyEntries);
            if (parts.Length < 2)
            {
                return FileInfoDialog.MiddleElideByWidth(path, availWidth, measure);
            }

            root = $@"\{parts[0]}";
            remaining = parts[1..];
        }
        else
        {
            var parts = path.Split('\\', StringSplitOptions.RemoveEmptyEntries);
            if (parts.Length < 2)
            {
                return FileInfoDialog.MiddleElideByWidth(path, availWidth, measure);
            }

            root = parts[0];
            remaining = parts[1..];
        }

        var filename = remaining[^1];
        var middle = remaining.Length > 1 ? remaining[..^1] : [];
        if (middle.Length == 0)
        {
            return FileInfoDialog.MiddleElideByWidth(path, availWidth, measure);
        }

        var minimal = $"{root}\\…\\{filename}";
        if (availWidth <= 0)
        {
            return minimal;
        }

        if (measure(minimal) > availWidth)
        {
            return FileInfoDialog.MiddleElideByWidth(path, availWidth, measure);
        }

        var tailCount = 0;
        var headCount = 0;

        string BuildCandidate(int head, int tail)
        {
            var omit = head + tail < middle.Length;
            var count = 1 + head + (omit ? 1 : 0) + tail + 1;
            var segments = new string[count];
            var idx = 0;
            segments[idx++] = root;
            for (var i = 0; i < head; i++)
            {
                segments[idx++] = middle[i];
            }
            if (omit)
            {
                segments[idx++] = "…";
            }
            for (var i = middle.Length - tail; i < middle.Length; i++)
            {
                segments[idx++] = middle[i];
            }
            segments[idx] = filename;
            return string.Join('\\', segments);
        }

        while (tailCount < middle.Length)
        {
            var candidate = BuildCandidate(headCount, tailCount + 1);
            if (measure(candidate) <= availWidth)
            {
                tailCount++;
            }
            else
            {
                break;
            }
        }

        while (headCount + tailCount < middle.Length)
        {
            var candidate = BuildCandidate(headCount + 1, tailCount);
            if (measure(candidate) <= availWidth)
            {
                headCount++;
            }
            else
            {
                break;
            }
        }

        return BuildCandidate(headCount, tailCount);
    }

    private static string DisplayStatusText(DisplayStatus status) => status switch
    {
        DisplayStatus.Completed => Strings.GetOr("completed", "Completed"),
        DisplayStatus.FileMissing => Strings.GetOr("file-missing", "File missing"),
        DisplayStatus.SigninRequired => Strings.GetOr("sign-in-required", "Sign-in required"),
        DisplayStatus.Failed => Strings.GetOr("failed", "Failed"),
        DisplayStatus.Downloading => Strings.GetOr("downloading", "Downloading"),
        DisplayStatus.Paused => Strings.GetOr("paused", "Paused"),
        DisplayStatus.Queued => Strings.GetOr("queued", "Queued"),
        DisplayStatus.Seeding => Strings.GetOr("seeding", "Seeding"),
        DisplayStatus.Stalled => Strings.GetOr("state-stalled", "Stalled"),
        DisplayStatus.Cancelled => Strings.GetOr("state-cancelled", "Cancelled"),
        _ => Strings.GetOr("failed", "Failed")
    };

    private static string FriendlyErrorText(FriendlyErrorKind kind, string host) => kind switch
    {
        FriendlyErrorKind.NeedsPassword => Strings.GetOr(
            "error-needs-password",
            "This server needs a username and password."),
        FriendlyErrorKind.Refused403 => Strings.GetOr(
            "error-refused-403",
            "The server refused the request (403)."),
        FriendlyErrorKind.Stalled => Strings.GetOr(
            "error-stalled",
            "The download stalled because the server stopped sending data."),
        FriendlyErrorKind.NotFound404 => Strings.GetOr(
            "error-not-found-404",
            "The server could not find the file (404)."),
        FriendlyErrorKind.CantReach => string.Format(
            CultureInfo.CurrentCulture,
            Strings.GetOr("cant-reach", "Can't reach {0}"),
            host),
        _ => Strings.GetOr("download-failed", "Download failed")
    };

    private string PopulateCategories()
    {
        var categories = new[] { CategoryTaxonomy.General.Name }
            .Concat(Gannet.Core.Organization.DownloadOrganizer.Categories.Where(
                c => !string.Equals(c, "General", StringComparison.OrdinalIgnoreCase)))
            .ToList();

        var initialCategory = string.IsNullOrWhiteSpace(_row.Category)
            ? CategoryTaxonomy.General.Name
            : _row.Category.Trim();

        if (!categories.Contains(initialCategory, StringComparer.OrdinalIgnoreCase))
        {
            categories.Add(initialCategory);
        }

        var selected = categories.First(
            c => string.Equals(c, initialCategory, StringComparison.OrdinalIgnoreCase));
        CategoryBox.ItemsSource = categories;
        CategoryBox.SelectedItem = selected;
        return selected;
    }

    private void UpdateCategoryHintVisibility()
    {
        if (_row.State == DownloadState.Completed)
        {
            CategoryHintText.Visibility = Visibility.Visible;
            return;
        }

        var current = (CategoryBox.SelectedItem as string) ?? _initialCategory;
        CategoryHintText.Visibility = !string.Equals(current, _initialCategory, StringComparison.OrdinalIgnoreCase)
            ? Visibility.Visible
            : Visibility.Collapsed;
    }

    private void RefreshState()
    {
        try
        {
            var state = _row.State;
            var isTorrent = _row.IsTorrentRow;
            var errorText = _row.ErrorLogText;
            var isLoginNeeded = IsLoginNeeded(state, errorText);
            _isLoginNeededPresentation = isLoginNeeded;
            var isMissing = IsMissingFile(_savedPath, state, File.Exists);

            _identityLocked = state is DownloadState.Running or DownloadState.Probing;
            UrlBox.IsReadOnly = _identityLocked;
            UrlBox.ToolTip = _identityLocked
                ? Strings.GetOr("properties-stop-to-change-address", "Stop the download to change the address.")
                : null;
            AuthUserBox.IsEnabled = !_identityLocked;
            AuthPassBox.IsEnabled = !_identityLocked;

            var displayName = string.IsNullOrWhiteSpace(_pendingFileName)
                ? (_row.FileNameText ?? "")
                : _pendingFileName;
            var displayStatus = DisplayStatusFor(state, isMissing, isLoginNeeded);
            FileNameText.Text = displayName;
            FileNameText.ToolTip = displayName;
            UpdateHeaderBadgeAndMetadata(displayName, displayStatus);

            var canRename = CanRenameCurrentFile(state, isMissing);
            FileNameButton.Visibility = _isRenaming ? Visibility.Collapsed : Visibility.Visible;
            FileNameButton.IsEnabled = canRename;
            UpdatePencilVisibility();

            var showAddressRow = !isTorrent && state is DownloadState.Error or DownloadState.Paused;

            // Source row (collapsed for torrents and while AddressRow is shown)
            if (isTorrent || showAddressRow)
            {
                SourceRow.Visibility = Visibility.Collapsed;
            }
            else
            {
                SourceRow.Visibility = Visibility.Visible;
                var nonRedownloadable = IsNonRedownloadableSource(_row.Url);
                var domain = SourceDomainFor(_row.Url);
                if (nonRedownloadable || domain is null)
                {
                    SourceDomainText.Text = Strings.GetOr(
                        "browser-download-no-redownload",
                        "Browser download (can't be downloaded again)");
                    SourceDomainText.ToolTip = null;
                    SourceDomainButton.IsEnabled = false;
                    SourceDomainChevron.Visibility = Visibility.Collapsed;
                    CopyUrlButton.Visibility = Visibility.Collapsed;
                    CopyUrlButton.IsEnabled = false;
                }
                else
                {
                    var maskedUrl = FileInfoDialog.MaskSensitiveQuery(_row.Url);
                    SourceDomainText.Text = domain;
                    SourceDomainText.ToolTip = maskedUrl;
                    SourceDomainButton.IsEnabled = true;
                    SourceDomainChevron.Visibility = Visibility.Visible;
                    CopyUrlButton.Visibility = Visibility.Visible;
                    CopyUrlButton.IsEnabled = true;
                    SourcePopupUrlText.Text = maskedUrl;
                }
            }

            // Category row (label-only for Completed)
            if (state == DownloadState.Completed)
            {
                CategoryBox.Visibility = Visibility.Collapsed;
                CategoryLabelText.Text = _row.CategoryLabel;
                CategoryLabelText.Visibility = Visibility.Visible;
                CategoryHintText.Visibility = Visibility.Visible;
            }
            else
            {
                CategoryBox.Visibility = Visibility.Visible;
                CategoryLabelText.Visibility = Visibility.Collapsed;
                UpdateCategoryHintVisibility();
            }

            // Progress block (Running / Probing / Paused)
            if (state is DownloadState.Running or DownloadState.Probing or DownloadState.Paused)
            {
                ProgressBlock.Visibility = Visibility.Visible;
                var percent = _row.PercentText == "--" || double.IsNaN(_row.Percent)
                    ? 0
                    : Math.Clamp(_row.Percent, 0, 100);
                TransferProgressBar.Value = percent;
                ProgressDetailText.Text = BuildProgressDetailText(state);
            }
            else
            {
                ProgressBlock.Visibility = Visibility.Collapsed;
            }

            // Queued block
            if (state == DownloadState.Queued)
            {
                QueuedBlock.Visibility = Visibility.Visible;
                QueuedDetailText.Text = !string.IsNullOrWhiteSpace(_stateDetailText)
                    ? _stateDetailText
                    : _row.QueueDisplayShort;
                if (_row.ScheduledStartUtc is { } scheduledStart)
                {
                    ScheduledStartText.Text = ScheduleTimeFormat.StartsText(scheduledStart);
                    ScheduledStartText.Visibility = Visibility.Visible;
                }
                else
                {
                    ScheduledStartText.Visibility = Visibility.Collapsed;
                }
            }
            else
            {
                QueuedBlock.Visibility = Visibility.Collapsed;
            }

            // Missing file notice
            MissingNotice.Visibility = isMissing ? Visibility.Visible : Visibility.Collapsed;

            // Failed block (Error, not login-needed)
            if (state == DownloadState.Error && !isLoginNeeded)
            {
                FailedBlock.Visibility = Visibility.Visible;
                var host = SourceDomainFor(_row.Url) ?? "server";
                var errorKind = ClassifyError(errorText, state, isLoginNeeded);
                FailedHeadlineText.Text = FriendlyErrorText(errorKind, host);

                var maskedDiagnostic = FileInfoDialog.MaskSensitiveQuery(errorText);
                DiagnosticText.Text = maskedDiagnostic;
                DiagnosticText.Visibility = _errorDetailsExpanded ? Visibility.Visible : Visibility.Collapsed;
                DetailsButton.Content = _errorDetailsExpanded
                    ? Strings.GetOr("hide-details", "Hide details")
                    : Strings.GetOr("details", "Details");
                CopyErrorButton.Visibility = Visibility.Visible;
                CopyErrorButton.IsEnabled = !string.IsNullOrWhiteSpace(maskedDiagnostic);
            }
            else
            {
                FailedBlock.Visibility = Visibility.Collapsed;
                DiagnosticText.Text = "";
                DiagnosticText.Visibility = Visibility.Collapsed;
            }

            // Login notice vs Address row + AuthFieldsPanel placement
            LoginNotice.Visibility = isLoginNeeded ? Visibility.Visible : Visibility.Collapsed;
            if (isLoginNeeded)
            {
                var host = SourceDomainFor(_row.Url) ?? "server";
                LoginDetailText.Text = FriendlyErrorText(FriendlyErrorKind.NeedsPassword, host);
                var maskedLoginDiagnostic = FileInfoDialog.MaskSensitiveQuery(errorText);
                LoginDiagnosticText.Text = maskedLoginDiagnostic;
                LoginDiagnosticText.Visibility = _loginDetailsExpanded && !string.IsNullOrWhiteSpace(maskedLoginDiagnostic)
                    ? Visibility.Visible
                    : Visibility.Collapsed;
                LoginDetailsButton.Visibility = string.IsNullOrWhiteSpace(maskedLoginDiagnostic)
                    ? Visibility.Collapsed
                    : Visibility.Visible;
                LoginDetailsButton.Content = _loginDetailsExpanded
                    ? Strings.GetOr("hide-details", "Hide details")
                    : Strings.GetOr("details", "Details");
                PlaceAuthFieldsPanel(inLoginNotice: true);
            }
            else
            {
                LoginDiagnosticText.Text = "";
                LoginDiagnosticText.Visibility = Visibility.Collapsed;
            }

            AddressRow.Visibility = showAddressRow ? Visibility.Visible : Visibility.Collapsed;
            if (!isLoginNeeded)
            {
                PlaceAuthFieldsPanel(inLoginNotice: false);
            }

            // Torrent block
            if (isTorrent)
            {
                TorrentBlock.Visibility = Visibility.Visible;
                RefreshTorrentDetails();
            }
            else
            {
                TorrentBlock.Visibility = Visibility.Collapsed;
            }

            // Location & Technical details
            UpdateLocationElision();
            RefreshTechnicalDetails();
            UpdatePrimaryButtons(state, isTorrent, isMissing, isLoginNeeded);
            UpdateAddressValidationAndAuth();
            UpdateDirtyAndFooter();

            if (state is DownloadState.Running or DownloadState.Probing)
            {
                if (!_liveTimer.IsEnabled) _liveTimer.Start();
            }
            else if (_liveTimer.IsEnabled)
            {
                _liveTimer.Stop();
            }
        }
        catch
        {
            // Guard against row disposal/mutation during live updates.
        }
    }

    private void UpdateHeaderBadgeAndMetadata(string displayName, DisplayStatus status)
    {
        var badge = FileTypeBadge.For(displayName);
        FileTypeBadgeText.Text = badge.Label;
        FileTypeBadgeTile.ToolTip = badge.Tooltip;
        AutomationProperties.SetName(FileTypeBadgeTile, $"File type: {badge.Label}");
        FileTypeIcon.Data = Geometry.Parse(FileTypeIconPathData(badge.Kind));

        var parts = new List<string>(4)
        {
            HeaderSizePart(_row.TotalSize, _row.Downloaded, _row.SizeText)
                ?? Strings.GetOr("size-unknown", "Size unknown")
        };
        if (!string.IsNullOrWhiteSpace(badge.Label))
        {
            parts.Add(badge.Label);
        }
        parts.Add(DisplayStatusText(status));
        if (_row.CompletedUtc is { } completed)
        {
            parts.Add(FormatTimestampShort(completed));
            MetadataText.ToolTip = FormatTimestampFull(completed);
        }
        else
        {
            MetadataText.ToolTip = null;
        }

        MetadataText.Text = string.Join(" · ", parts);
    }

    private string BuildProgressDetailText(DownloadState state)
    {
        if (state == DownloadState.Paused)
        {
            var reason = !string.IsNullOrWhiteSpace(_row.StatusText)
                ? _row.StatusText
                : Strings.GetOr("state-paused", "Paused");
            return _row.PercentText is not ("--" or "")
                ? $"{_row.PercentText} · {reason}"
                : reason;
        }

        var parts = new List<string>(3);
        var speed = _row.SpeedText is not ("--" or "")
            ? _row.SpeedText
            : (state == DownloadState.Probing
                ? Strings.GetOr("timeline-contacting", "Contacting server")
                : Strings.GetOr("starting", "Starting"));
        parts.Add(speed);

        if (_row.TimeLeftText is not ("--" or ""))
        {
            parts.Add(string.Format(
                CultureInfo.CurrentCulture,
                Strings.GetOr("time-left", "{0} left"),
                _row.TimeLeftText));
        }

        var conns = _row.ObservedConnections is { } observed && observed > 0
            ? observed
            : (_row.Connections > 0 ? _row.Connections : 0);
        if (conns > 0)
        {
            parts.Add(FormatConnectionsCount(conns));
        }

        return string.Join(" · ", parts);
    }

    internal static string FormatConnectionsCount(long count)
    {
        var template = count == 1
            ? Strings.GetOr("connections-count-singular", "{0} connection")
            : Strings.GetOr("connections-count", "{0} connections");
        return string.Format(CultureInfo.CurrentCulture, template, count);
    }

    private void RefreshTorrentDetails()
    {
        var hash = _row.TorrentInfoHash ?? "";
        TorrentInfoHashText.Text = string.IsNullOrWhiteSpace(hash) ? "—" : hash;
        TorrentInfoHashText.ToolTip = string.IsNullOrWhiteSpace(hash) ? null : hash;
        CopyInfoHashButton.IsEnabled = !string.IsNullOrWhiteSpace(hash);

        var uploaded = Math.Max(0, _row.PriorSessionUploadedBytes) + Math.Max(0, _row.TorrentUploadedBytes);
        TorrentRatioValueText.Text = _row.Downloaded > 0
            ? (uploaded / (double)_row.Downloaded).ToString("F2", CultureInfo.CurrentCulture)
            : "—";

        TorrentPeersValueText.Text = _row.TorrentSeeders > 0 || _row.TorrentConnections > 0
            ? string.Format(
                CultureInfo.CurrentCulture,
                Strings.GetOr("torrent-swarm-counts", "{0} seeds · {1} peers"),
                _row.TorrentSeeders,
                _row.TorrentConnections)
            : "—";

        var files = _row.TorrentAllFiles ?? _row.TorrentSelectedFiles;
        if (files is { Count: > 0 })
        {
            TorrentFilesList.ItemsSource = files
                .Select(f => new TorrentFileDisplayItem(f.Path, HumanSize(Math.Max(0, f.Length))))
                .ToList();
            TorrentFilesList.Visibility = Visibility.Visible;
            TorrentFilesEmptyText.Visibility = Visibility.Collapsed;
        }
        else
        {
            TorrentFilesList.ItemsSource = null;
            TorrentFilesList.Visibility = Visibility.Collapsed;
            TorrentFilesEmptyText.Visibility = Visibility.Visible;
        }
    }

    private void RefreshTechnicalDetails()
    {
        var maskedUrl = FileInfoDialog.MaskSensitiveQuery(_row.Url);
        TechUrlText.ToolTip = string.IsNullOrWhiteSpace(maskedUrl) ? null : maskedUrl;
        TechUrlRow.Visibility = string.IsNullOrWhiteSpace(maskedUrl) ? Visibility.Collapsed : Visibility.Visible;
        UpdateTechnicalUrlElision();

        var maskedRef = FileInfoDialog.MaskSensitiveQuery(_row.Referrer);
        TechReferrerText.Text = string.IsNullOrWhiteSpace(maskedRef) ? "—" : maskedRef;
        TechReferrerText.ToolTip = string.IsNullOrWhiteSpace(maskedRef) ? null : maskedRef;
        TechReferrerRow.Visibility = string.IsNullOrWhiteSpace(maskedRef) ? Visibility.Collapsed : Visibility.Visible;

        if (_row.CompletedUtc is { } completed)
        {
            var fullCompleted = FormatTimestampFull(completed);
            TechCompletedTimeText.Text = fullCompleted;
            TechCompletedTimeText.ToolTip = fullCompleted;
            TechCompletedRow.Visibility = Visibility.Visible;
        }
        else
        {
            TechCompletedTimeText.Text = "—";
            TechCompletedTimeText.ToolTip = null;
            TechCompletedRow.Visibility = Visibility.Collapsed;
        }

        TimeSpan? duration = null;
        if (_row.StartedUtc is { } started)
        {
            var end = _row.CompletedUtc ?? DateTime.UtcNow;
            var span = end - started;
            duration = span < TimeSpan.Zero ? TimeSpan.Zero : span;
        }

        TechDurationText.Text = duration is { } d ? FormatDurationCompact(d) : "—";
        TechDurationRow.Visibility = duration is { TotalSeconds: >= 2 } ? Visibility.Visible : Visibility.Collapsed;

        var bytes = _row.Downloaded > 0
            ? _row.Downloaded
            : (_row.State is DownloadState.Completed or DownloadState.Seeding ? _row.TotalSize : 0);
        var hasAverageSpeed = duration is { TotalSeconds: >= 0.5 } && bytes > 0;
        TechAverageSpeedText.Text = hasAverageSpeed && duration is { } avgDur
            ? HumanRate(bytes / avgDur.TotalSeconds)
            : "—";
        TechAverageSpeedRow.Visibility = hasAverageSpeed ? Visibility.Visible : Visibility.Collapsed;

        var conns = _row.ObservedConnections ?? (_row.Connections > 0 ? _row.Connections : (long?)null);
        TechConnectionsText.Text = conns?.ToString(CultureInfo.CurrentCulture) ?? "—";
        TechConnectionsRow.Visibility = conns is not null ? Visibility.Visible : Visibility.Collapsed;

        TechResumableText.Text = _row.CanResume
            ? Strings.GetOr("yes", "Yes")
            : Strings.GetOr("no", "No");
        TechResumableRow.Visibility = Visibility.Visible;

        // Neither DownloadRow nor DownloadJournalData stores a numeric resume count.
        TechResumeCountText.Text = "—";
        TechResumeCountRow.Visibility = Visibility.Collapsed;

        UpdateCalculateHashButtonState();
        CopySha256Button.IsEnabled = !string.IsNullOrWhiteSpace(_computedSha256);

        var hasItemId = !string.IsNullOrWhiteSpace(_row.CycleId);
        TechItemIdText.Text = hasItemId ? _row.CycleId : "—";
        TechItemIdText.ToolTip = hasItemId ? _row.CycleId : null;
        CopyItemIdButton.IsEnabled = hasItemId;
        TechItemIdRow.Visibility = hasItemId ? Visibility.Visible : Visibility.Collapsed;

        UpdateSha256Elision();
    }

    private void UpdatePrimaryButtons(DownloadState state, bool isTorrent, bool isMissing, bool isLoginNeeded)
    {
        var action = PrimaryActionFor(state, isTorrent, isMissing, isLoginNeeded);
        PrimaryActionButton.Tag = action;

        switch (action)
        {
            case PrimaryAction.OpenFile:
                PrimaryActionButton.Content = WithAccessKey(Strings.GetOr("open-file", "Open file"));
                PrimaryActionButton.Visibility = Visibility.Visible;
                break;
            case PrimaryAction.Locate:
                PrimaryActionButton.Content = Strings.GetOr("locate-ellipsis", "Locate…");
                PrimaryActionButton.Visibility = Visibility.Visible;
                break;
            case PrimaryAction.Pause:
                PrimaryActionButton.Content = Strings.GetOr("pause", "Pause");
                PrimaryActionButton.Visibility = Visibility.Visible;
                break;
            case PrimaryAction.Resume:
                PrimaryActionButton.Content = Strings.GetOr("upd-resume", "Resume");
                PrimaryActionButton.Visibility = Visibility.Visible;
                break;
            case PrimaryAction.StartNow:
                PrimaryActionButton.Content = Strings.GetOr("start-now", "Start now");
                PrimaryActionButton.Visibility = Visibility.Visible;
                break;
            case PrimaryAction.Retry:
                PrimaryActionButton.Content = Strings.GetOr("retry-2", "Retry");
                PrimaryActionButton.Visibility = Visibility.Visible;
                break;
            case PrimaryAction.SignIn:
                PrimaryActionButton.Content = Strings.GetOr("sign-in", "Sign in");
                PrimaryActionButton.Visibility = Visibility.Visible;
                break;
            default:
                PrimaryActionButton.Visibility = Visibility.Collapsed;
                break;
        }

        if (action == PrimaryAction.Locate)
        {
            DownloadAgainSecondaryButton.Visibility = Visibility.Visible;
            DownloadAgainSecondaryButton.IsEnabled = !IsNonRedownloadableSource(_row.Url);
        }
        else
        {
            DownloadAgainSecondaryButton.Visibility = Visibility.Collapsed;
        }

        var showInFolder = state == DownloadState.Completed && !isMissing;
        ShowInFolderButton.Visibility = showInFolder
            ? Visibility.Visible
            : Visibility.Collapsed;
        var folderDir = Path.GetDirectoryName(_savedPath);
        ShowInFolderButton.IsEnabled = !string.IsNullOrWhiteSpace(folderDir) && Directory.Exists(folderDir);
        ShowInFolderButton.Content = WithAccessKey(Strings.GetOr("show-in-folder", "Show in folder"));
    }

    private void PlaceAuthFieldsPanel(bool inLoginNotice)
    {
        var target = inLoginNotice ? LoginAuthSlot : AddressAuthSlot;
        if (AuthFieldsPanel.Parent is Panel currentParent && !ReferenceEquals(currentParent, target))
        {
            currentParent.Children.Remove(AuthFieldsPanel);
            target.Children.Add(AuthFieldsPanel);
        }

        if (inLoginNotice)
        {
            AddressAuthSlot.Visibility = Visibility.Collapsed;
            AuthFieldsPanel.Visibility = Visibility.Visible;
        }
        else
        {
            var initialUrl = _initialSnapshot?.Url ?? (_row.Url ?? "").Trim();
            var addressEditing = AddressRow.Visibility == Visibility.Visible
                && !string.Equals(Url, initialUrl, StringComparison.OrdinalIgnoreCase);
            AddressAuthSlot.Visibility = addressEditing ? Visibility.Visible : Visibility.Collapsed;
            AuthFieldsPanel.Visibility = addressEditing ? Visibility.Visible : Visibility.Collapsed;
        }
    }

    private bool IsAuthPanelActive() =>
        AuthFieldsPanel.Visibility == Visibility.Visible
        && (LoginNotice.Visibility == Visibility.Visible || AddressRow.Visibility == Visibility.Visible);

    private void UpdateAddressValidationAndAuth()
    {
        if (LoginNotice.Visibility != Visibility.Visible)
        {
            PlaceAuthFieldsPanel(inLoginNotice: false);
        }

        var initialUrl = _initialSnapshot?.Url ?? (_row.Url ?? "").Trim();
        var addressChanged = AddressRow.Visibility == Visibility.Visible
            && !string.Equals(Url, initialUrl, StringComparison.OrdinalIgnoreCase);

        AddressHintText.Visibility = addressChanged ? Visibility.Visible : Visibility.Collapsed;
        AddressCopyButton.IsEnabled = AddressRow.Visibility == Visibility.Visible
            && !string.IsNullOrWhiteSpace(UrlBox.Text);

        if (addressChanged && !IsValidAddressUrl(Url))
        {
            AddressErrorText.Text = Strings.GetOr("enter-valid-url-or-ftp", "Enter a valid http(s) or ftp address.");
            AddressErrorText.Visibility = Visibility.Visible;
        }
        else
        {
            AddressErrorText.Text = "";
            AddressErrorText.Visibility = Visibility.Collapsed;
        }
    }

    private PropertiesSnapshot CurrentSnapshot() =>
        new(_pendingFileName, Category, Description, Url, AuthUser, AuthPass);

    private bool IsDirtyNow() => IsDirty(_initialSnapshot, CurrentSnapshot());

    private bool IsFormValid()
    {
        if (!string.Equals(_pendingFileName, _initialSnapshot.FileName, StringComparison.Ordinal))
        {
            if (ValidateRename(_pendingFileName, _initialSnapshot.FileName, CandidateExistsInDirectory) != RenameError.None)
            {
                return false;
            }
        }

        if (AddressRow.Visibility == Visibility.Visible
            && !string.Equals(Url, _initialSnapshot.Url, StringComparison.OrdinalIgnoreCase)
            && !IsValidAddressUrl(Url))
        {
            return false;
        }

        return true;
    }

    private void UpdateDirtyAndFooter()
    {
        if (_initializing) return;
        var dirty = IsDirtyNow();
        var valid = IsFormValid();
        var footerMode = FooterModeFor(dirty, _isLoginNeededPresentation);
        var showCancelSave = footerMode == FooterMode.CancelSave;

        CloseButtonFooter.Visibility = showCancelSave ? Visibility.Collapsed : Visibility.Visible;
        CancelButtonFooter.Visibility = showCancelSave ? Visibility.Visible : Visibility.Collapsed;
        SaveButton.Visibility = showCancelSave ? Visibility.Visible : Visibility.Collapsed;
        SaveButton.IsEnabled = showCancelSave && valid;

        var primaryStyleKey = dirty && !_isLoginNeededPresentation
            ? "DialogSecondaryButtonStyle"
            : "DialogPrimaryButtonStyle";
        if (TryFindResource(primaryStyleKey) is Style style)
        {
            PrimaryActionButton.Style = style;
        }
    }

    private void UpdateNotesPlaceholder()
    {
        NotesPlaceholderText.Visibility =
            string.IsNullOrEmpty(DescriptionBox.Text) && !DescriptionBox.IsKeyboardFocusWithin
                ? Visibility.Visible
                : Visibility.Collapsed;
    }

    private void UpdateVerifyHashPlaceholder()
    {
        VerifyHashPlaceholder.Visibility =
            string.IsNullOrEmpty(VerifyHashBox.Text) && !VerifyHashBox.IsKeyboardFocusWithin
                ? Visibility.Visible
                : Visibility.Collapsed;
    }

    private void UpdateHashVerification()
    {
        UpdateVerifyHashPlaceholder();
        var expected = VerifyHashBox.Text.Trim();
        if (string.IsNullOrWhiteSpace(_computedSha256) || string.IsNullOrWhiteSpace(expected))
        {
            VerifyHashResultText.Visibility = Visibility.Collapsed;
            VerifyHashResultText.Text = "";
            return;
        }

        var matches = string.Equals(_computedSha256, expected, StringComparison.OrdinalIgnoreCase);
        VerifyHashResultText.Text = matches
            ? Strings.GetOr("hash-matches", "Matches")
            : Strings.GetOr("hash-does-not-match", "Does not match");
        VerifyHashResultText.Foreground = (Brush)FindResource(matches ? "EmeraldBrush" : "ErrorTextBrush");
        VerifyHashResultText.Visibility = Visibility.Visible;
    }

    private void OnRenameClick(object sender, RoutedEventArgs e) => StartRename();

    private void StartRename()
    {
        if (_isRenaming || !CanRenameCurrentFile(_row.State)) return;
        _isRenaming = true;
        FileNameButton.Visibility = Visibility.Collapsed;
        FileNameEditBox.Text = _pendingFileName;
        FileNameEditBox.Visibility = Visibility.Visible;
        RenameErrorText.Visibility = Visibility.Collapsed;
        UpdatePencilVisibility();

        var stemLen = Path.GetFileNameWithoutExtension(_pendingFileName).Length;
        FileNameEditBox.Focus();
        if (stemLen > 0 && stemLen <= FileNameEditBox.Text.Length)
        {
            FileNameEditBox.Select(0, stemLen);
        }
        else
        {
            FileNameEditBox.SelectAll();
        }
    }

    private void OnFileNameButtonPreviewKeyDown(object sender, KeyEventArgs e)
    {
        if (e.Key == Key.F2 && CanRenameCurrentFile(_row.State) && !_isRenaming)
        {
            StartRename();
            e.Handled = true;
        }
    }

    private void OnFileNameButtonInteractionChanged(object sender, RoutedEventArgs e) =>
        UpdatePencilVisibility();

    private void UpdatePencilVisibility()
    {
        if (PencilIcon is null || FileNameButton is null) return;
        var canRename = FileNameButton.IsEnabled && !_isRenaming;
        PencilIcon.Visibility = canRename ? Visibility.Visible : Visibility.Collapsed;
        PencilIcon.Opacity = canRename && (FileNameButton.IsMouseOver || FileNameButton.IsKeyboardFocusWithin)
            ? 1.0
            : 0.0;
    }

    private void OnFileNameEditLostFocus(object sender, RoutedEventArgs e)
    {
        if (!_isRenaming) return;
        CommitRename(stayOpenOnError: false);
    }

    private void CommitRename(bool stayOpenOnError)
    {
        var candidate = (FileNameEditBox.Text ?? "").Trim();
        var error = ValidateRename(candidate, _initialSnapshot.FileName, CandidateExistsInDirectory);

        if (error != RenameError.None)
        {
            RenameErrorText.Text = RenameErrorMessage(error);
            RenameErrorText.Visibility = Visibility.Visible;
            if (stayOpenOnError)
            {
                FileNameEditBox.Focus();
                return;
            }

            _pendingFileName = candidate;
            _isRenaming = false;
            FileNameEditBox.Visibility = Visibility.Collapsed;
            FileNameText.Text = string.IsNullOrWhiteSpace(candidate) ? _initialSnapshot.FileName : candidate;
            FileNameButton.Visibility = Visibility.Visible;
            FileNameButton.IsEnabled = CanRenameCurrentFile(_row.State);
            UpdatePencilVisibility();
            UpdateDirtyAndFooter();
            return;
        }

        _pendingFileName = candidate;
        _isRenaming = false;
        FileNameEditBox.Visibility = Visibility.Collapsed;
        RenameErrorText.Text = "";
        RenameErrorText.Visibility = Visibility.Collapsed;
        FileNameText.Text = candidate;
        FileNameText.ToolTip = candidate;
        FileNameButton.Visibility = Visibility.Visible;
        FileNameButton.IsEnabled = CanRenameCurrentFile(_row.State);
        UpdatePencilVisibility();
        var state = _row.State;
        var isMissing = IsMissingFile(_savedPath, state, File.Exists);
        var isLoginNeeded = IsLoginNeeded(state, _row.ErrorLogText);
        UpdateHeaderBadgeAndMetadata(candidate, DisplayStatusFor(state, isMissing, isLoginNeeded));
        UpdateDirtyAndFooter();
    }

    private void CancelRename()
    {
        _isRenaming = false;
        FileNameEditBox.Visibility = Visibility.Collapsed;
        FileNameText.Text = _pendingFileName;
        FileNameButton.Visibility = Visibility.Visible;
        FileNameButton.IsEnabled = CanRenameCurrentFile(_row.State);
        UpdatePencilVisibility();
        var priorError = ValidateRename(_pendingFileName, _initialSnapshot.FileName, CandidateExistsInDirectory);
        if (priorError == RenameError.None || string.Equals(_pendingFileName, _initialSnapshot.FileName, StringComparison.Ordinal))
        {
            RenameErrorText.Text = "";
            RenameErrorText.Visibility = Visibility.Collapsed;
        }
    }

    private bool CandidateExistsInDirectory(string candidateName)
    {
        try
        {
            var dir = Path.GetDirectoryName(_savedPath);
            if (string.IsNullOrWhiteSpace(dir)) return false;
            return File.Exists(Path.Combine(dir, candidateName));
        }
        catch
        {
            return false;
        }
    }

    private static string RenameErrorMessage(RenameError error) => error switch
    {
        RenameError.Empty => Strings.GetOr("rename-err-empty", "Enter a file name."),
        RenameError.InvalidChars => Strings.GetOr("rename-err-invalid-chars", "File name contains invalid characters."),
        RenameError.TrailingDotOrSpace => Strings.GetOr("rename-err-trailing", "File name cannot end with a dot or space."),
        RenameError.ReservedName => Strings.GetOr("rename-err-reserved", "That file name is reserved by Windows."),
        RenameError.ExtensionChanged => Strings.GetOr("rename-err-extension", "Changing the file extension is not allowed here."),
        RenameError.Conflict => Strings.GetOr("rename-err-conflict", "A file with that name already exists in this folder."),
        _ => ""
    };

    private void OnToggleErrorDetails(object sender, RoutedEventArgs e)
    {
        _errorDetailsExpanded = !_errorDetailsExpanded;
        DiagnosticText.Visibility = _errorDetailsExpanded ? Visibility.Visible : Visibility.Collapsed;
        DetailsButton.Content = _errorDetailsExpanded
            ? Strings.GetOr("hide-details", "Hide details")
            : Strings.GetOr("details", "Details");
    }

    private void OnToggleLoginDetails(object sender, RoutedEventArgs e)
    {
        _loginDetailsExpanded = !_loginDetailsExpanded;
        LoginDiagnosticText.Visibility = _loginDetailsExpanded && !string.IsNullOrWhiteSpace(LoginDiagnosticText.Text)
            ? Visibility.Visible
            : Visibility.Collapsed;
        LoginDetailsButton.Content = _loginDetailsExpanded
            ? Strings.GetOr("hide-details", "Hide details")
            : Strings.GetOr("details", "Details");
    }

    private async void OnCopyError(object sender, RoutedEventArgs e)
    {
        var text = DiagnosticText.Text;
        if (string.IsNullOrWhiteSpace(text)) return;
        try
        {
            Clipboard.SetText(text);
            CopyErrorButton.Content = Strings.GetOr("copied", "Copied");
        }
        catch (System.Runtime.InteropServices.COMException)
        {
            CopyErrorButton.Content = Strings.GetOr("copy-failed", "Copy failed");
        }

        await Task.Delay(1200);
        if (IsLoaded) CopyErrorButton.Content = Strings.GetOr("copy-error", "Copy error");
    }

    private async Task CopyWithTooltipFeedbackAsync(Button button, string text, string tooltipKey, string tooltipFallback)
    {
        if (string.IsNullOrWhiteSpace(text)) return;
        try
        {
            Clipboard.SetText(text);
            button.ToolTip = Strings.GetOr("copied", "Copied");
        }
        catch (System.Runtime.InteropServices.COMException)
        {
            button.ToolTip = Strings.GetOr("copy-failed", "Copy failed");
        }

        await Task.Delay(1200);
        if (IsLoaded)
        {
            button.ToolTip = Strings.GetOr(tooltipKey, tooltipFallback);
        }
    }

    private async void OnCopyPath(object sender, RoutedEventArgs e) =>
        await CopyWithTooltipFeedbackAsync(CopyPathButton, _savedPath, "copy-path", "Copy path");

    private async void OnCopyUrl(object sender, RoutedEventArgs e)
    {
        var text = AddressRow.Visibility == Visibility.Visible
            ? UrlBox.Text.Trim()
            : (_row.Url ?? "").Trim();
        var button = sender as Button ?? (AddressRow.Visibility == Visibility.Visible ? AddressCopyButton : CopyUrlButton);
        await CopyWithTooltipFeedbackAsync(button, text, "copy-link", "Copy link");
    }

    private async void OnCopySha256(object sender, RoutedEventArgs e) =>
        await CopyWithTooltipFeedbackAsync(CopySha256Button, _computedSha256, "copy-sha256", "Copy SHA-256");

    private async void OnCopyItemId(object sender, RoutedEventArgs e) =>
        await CopyWithTooltipFeedbackAsync(CopyItemIdButton, _row.CycleId ?? "", "copy-item-id", "Copy item ID");

    private async void OnCopyPopupUrl(object sender, RoutedEventArgs e)
    {
        var text = _row.Url ?? "";
        if (string.IsNullOrWhiteSpace(text)) return;
        try
        {
            Clipboard.SetText(text);
            SourcePopupCopyButton.Content = Strings.GetOr("copied", "Copied");
        }
        catch (System.Runtime.InteropServices.COMException)
        {
            SourcePopupCopyButton.Content = Strings.GetOr("copy-failed", "Copy failed");
        }

        await Task.Delay(1200);
        if (IsLoaded) SourcePopupCopyButton.Content = Strings.GetOr("copy-url", "Copy URL");
    }

    private async void OnCopyInfoHash(object sender, RoutedEventArgs e)
    {
        var hash = _row.TorrentInfoHash ?? "";
        if (string.IsNullOrWhiteSpace(hash)) return;
        try
        {
            Clipboard.SetText(hash);
            CopyInfoHashButton.Content = Strings.GetOr("copied", "Copied");
        }
        catch (System.Runtime.InteropServices.COMException)
        {
            CopyInfoHashButton.Content = Strings.GetOr("copy-failed", "Copy failed");
        }

        await Task.Delay(1200);
        if (IsLoaded) CopyInfoHashButton.Content = Strings.GetOr("copy", "Copy");
    }

    private void OnCopyPathMenuClick(object sender, RoutedEventArgs e)
    {
        if (string.IsNullOrWhiteSpace(_savedPath)) return;
        try { Clipboard.SetText(_savedPath); } catch { }
    }

    private void OnSourceInfoClick(object sender, RoutedEventArgs e)
    {
        if (SourcePopup is null) return;
        if (SourcePopup.IsOpen)
        {
            SourcePopup.IsOpen = false;
            return;
        }

        SourcePopupUrlText.Text = FileInfoDialog.MaskSensitiveQuery(_row.Url);
        SourcePopup.IsOpen = true;
    }

    private void OnOpenFolder(object sender, RoutedEventArgs e)
    {
        try
        {
            if (!File.Exists(_savedPath))
            {
                MessageBox.Show(
                    this,
                    Strings.GetOr("properties-saved-file-missing", "The saved file no longer exists on disk."),
                    Strings.Get("properties"),
                    MessageBoxButton.OK,
                    MessageBoxImage.Information);
                return;
            }

            Process.Start(CompletionSafetyGuard.OpenFolderSelect(_savedPath));
        }
        catch (Exception ex)
        {
            var msg = Strings.IsReady
                ? Strings.Format("properties-could-not-open-folder", ex.Message)
                : "Could not open the folder: " + ex.Message;
            MessageBox.Show(this, msg, Strings.Get("properties"), MessageBoxButton.OK, MessageBoxImage.Warning);
        }
    }

    private void OnPrimaryActionClick(object sender, RoutedEventArgs e)
    {
        if (PrimaryActionButton.Tag is not PrimaryAction action) return;

        switch (action)
        {
            case PrimaryAction.OpenFile:
                if (!ConfirmDiscardIfDirty()) return;
                try
                {
                    if (File.Exists(_savedPath))
                    {
                        Process.Start(new ProcessStartInfo(_savedPath) { UseShellExecute = true });
                    }
                    else
                    {
                        RefreshState();
                        return;
                    }
                }
                catch
                {
                }
                _confirmedDiscard = true;
                Close();
                break;

            case PrimaryAction.Locate:
                InvokeActionAndClose(LocateRequested);
                break;
            case PrimaryAction.Pause:
                InvokeActionAndClose(PauseRequested);
                break;
            case PrimaryAction.Resume:
                InvokeActionAndClose(ResumeRequested);
                break;
            case PrimaryAction.StartNow:
                InvokeActionAndClose(StartNowRequested);
                break;
            case PrimaryAction.Retry:
                InvokeActionAndClose(RetryRequested);
                break;
            case PrimaryAction.SignIn:
                ExecuteSignIn();
                break;
        }
    }

    private void ExecuteSignIn()
    {
        if (AddressRow.Visibility == Visibility.Visible
            && !string.Equals(Url, _initialSnapshot.Url, StringComparison.OrdinalIgnoreCase)
            && !IsValidAddressUrl(Url))
        {
            UpdateAddressValidationAndAuth();
            UrlBox.Focus();
            return;
        }

        if (string.IsNullOrWhiteSpace(AuthUserBox.Text))
        {
            AuthUserBox.Focus();
            return;
        }

        _authTouched = true;
        _confirmedDiscard = true;
        DialogResult = true;
    }

    private void OnMoreActionsClick(object sender, RoutedEventArgs e)
    {
        MenuDownloadAgain.IsEnabled = DownloadAgainRequested != null && !IsNonRedownloadableSource(_row.Url);
        MenuMoveTo.IsEnabled = MoveToRequested != null;
        MenuCopyPath.IsEnabled = !string.IsNullOrWhiteSpace(_savedPath);
        MenuRemoveFromList.IsEnabled = RemoveRequested != null;
        MenuDeleteFile.IsEnabled = DeleteFileRequested != null;

        MoreActionsMenu.PlacementTarget = MoreActionsButton;
        MoreActionsMenu.Placement = PlacementMode.Top;
        MoreActionsMenu.IsOpen = true;
    }

    private void OnMoreActionsMenuOpened(object sender, RoutedEventArgs e)
    {
        if (sender is not ContextMenu menu) return;
        ApplyMoreActionsMenuOffset(menu, allowDefer: true);
    }

    private void ApplyMoreActionsMenuOffset(ContextMenu menu, bool allowDefer)
    {
        if (MoreActionsButton is null) return;
        if (menu.ActualWidth <= 0)
        {
            menu.Measure(new Size(double.PositiveInfinity, double.PositiveInfinity));
        }

        var menuWidth = menu.ActualWidth;
        if (menuWidth <= 0)
        {
            if (allowDefer && !_moreActionsMenuOffsetPending)
            {
                _moreActionsMenuOffsetPending = true;
                Dispatcher.BeginInvoke(DispatcherPriority.Input, () =>
                {
                    _moreActionsMenuOffsetPending = false;
                    if (menu.IsOpen) ApplyMoreActionsMenuOffset(menu, allowDefer: false);
                });
            }
            return;
        }

        menu.HorizontalOffset = MoreActionsButton.ActualWidth - menuWidth;
    }

    private void OnDownloadAgainClick(object sender, RoutedEventArgs e)
    {
        if (IsNonRedownloadableSource(_row.Url)) return;
        InvokeActionAndClose(DownloadAgainRequested);
    }

    private void OnMoveToClick(object sender, RoutedEventArgs e) => InvokeActionAndClose(MoveToRequested);
    private void OnRemoveClick(object sender, RoutedEventArgs e) => InvokeActionAndClose(RemoveRequested);
    private void OnDeleteFileClick(object sender, RoutedEventArgs e) => InvokeActionAndClose(DeleteFileRequested);

    private void InvokeActionAndClose(Action? callback)
    {
        if (!ConfirmDiscardIfDirty()) return;
        callback?.Invoke();
        _confirmedDiscard = true;
        Close();
    }

    private bool CanRenameCurrentFile(DownloadState state) =>
        CanRenameCurrentFile(state, IsMissingFile(_savedPath, state, File.Exists));

    private bool CanRenameCurrentFile(DownloadState state, bool isMissing) =>
        state == DownloadState.Completed
        && !isMissing
        && !string.IsNullOrWhiteSpace(_savedPath);

    private void UpdateCalculateHashButtonState()
    {
        var fileExists = File.Exists(_savedPath);
        CalculateHashButton.IsEnabled = !_isCalculatingHash && fileExists;
        CalculateHashButton.ToolTip = _isCalculatingHash
            ? Strings.GetOr("calculating", "Calculating…")
            : (!fileExists
                ? Strings.GetOr("file-not-found-short", "File not found")
                : null);
    }

    private async void OnCalculateSha256(object sender, RoutedEventArgs e)
    {
        if (!File.Exists(_savedPath))
        {
            UpdateCalculateHashButtonState();
            return;
        }

        _hashCts?.Cancel();
        _hashCts?.Dispose();
        var cts = new CancellationTokenSource();
        _hashCts = cts;
        var ct = cts.Token;

        _isCalculatingHash = true;
        SetHashSpinnerVisible(true);
        UpdateCalculateHashButtonState();
        CopySha256Button.IsEnabled = false;
        Sha256ResultText.Visibility = Visibility.Collapsed;

        try
        {
            var path = _savedPath;
            var hex = await Task.Run(async () =>
            {
                await using var stream = new FileStream(
                    path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite, 81920, useAsync: true);
                using var sha = SHA256.Create();
                var hash = await sha.ComputeHashAsync(stream, ct).ConfigureAwait(false);
                return Convert.ToHexString(hash).ToLowerInvariant();
            }, ct);

            if (!IsLoaded || ct.IsCancellationRequested) return;
            _computedSha256 = hex;
            Sha256ResultText.ToolTip = hex;
            Sha256ResultText.Visibility = Visibility.Visible;
            CopySha256Button.IsEnabled = true;
            UpdateSha256Elision();
            UpdateHashVerification();
        }
        catch (OperationCanceledException)
        {
        }
        catch
        {
            if (IsLoaded)
            {
                _computedSha256 = "";
                Sha256ResultText.Text = "—";
                Sha256ResultText.ToolTip = null;
                Sha256ResultText.Visibility = Visibility.Visible;
                CopySha256Button.IsEnabled = false;
            }
        }
        finally
        {
            if (ReferenceEquals(_hashCts, cts))
            {
                _isCalculatingHash = false;
            }
            if (IsLoaded)
            {
                SetHashSpinnerVisible(false);
                UpdateCalculateHashButtonState();
                CopySha256Button.IsEnabled = !string.IsNullOrWhiteSpace(_computedSha256);
            }
        }
    }

    private void SetHashSpinnerVisible(bool visible)
    {
        if (HashSpinner is null) return;
        HashSpinner.Visibility = visible ? Visibility.Visible : Visibility.Collapsed;
        if (!visible)
        {
            if (_hashSpinnerRunning && _hashSpinnerStoryboard is not null)
            {
                _hashSpinnerStoryboard.Stop(HashSpinner);
                _hashSpinnerRunning = false;
            }
            if (HashSpinnerRotate is not null) HashSpinnerRotate.Angle = 0;
            return;
        }

        if (_hashSpinnerRunning || HashSpinnerRotate is null) return;
        var duration = ThemeManager.FastMotionDuration;
        if (!duration.HasTimeSpan || duration.TimeSpan <= TimeSpan.Zero) return;
        if (_hashSpinnerStoryboard is null)
        {
            var anim = new DoubleAnimation(0, 360, duration)
            {
                RepeatBehavior = RepeatBehavior.Forever
            };
            Storyboard.SetTarget(anim, HashSpinner);
            Storyboard.SetTargetProperty(anim, new PropertyPath("(UIElement.RenderTransform).(RotateTransform.Angle)"));
            _hashSpinnerStoryboard = new Storyboard();
            _hashSpinnerStoryboard.Children.Add(anim);
        }
        _hashSpinnerStoryboard.Begin(HashSpinner, isControllable: true);
        _hashSpinnerRunning = true;
    }

    private bool ConfirmDiscardIfDirty()
    {
        if (!IsDirtyNow()) return true;
        var result = MessageBox.Show(
            this,
            Strings.GetOr("unsaved-changes-discard", "You have unsaved changes. Discard them?"),
            Strings.GetOr("download-properties", "Download Properties"),
            MessageBoxButton.YesNo,
            MessageBoxImage.Warning);

        if (result == MessageBoxResult.Yes)
        {
            _confirmedDiscard = true;
            return true;
        }

        return false;
    }

    private void OnClose(object sender, RoutedEventArgs e)
    {
        if (ConfirmDiscardIfDirty())
        {
            Close();
        }
    }

    private void OnOk(object sender, RoutedEventArgs e)
    {
        if (_isRenaming)
        {
            CommitRename(stayOpenOnError: true);
            if (_isRenaming) return;
        }

        if (!string.Equals(_pendingFileName, _initialSnapshot.FileName, StringComparison.Ordinal))
        {
            var renameError = ValidateRename(_pendingFileName, _initialSnapshot.FileName, CandidateExistsInDirectory);
            if (renameError != RenameError.None)
            {
                RenameErrorText.Text = RenameErrorMessage(renameError);
                RenameErrorText.Visibility = Visibility.Visible;
                return;
            }
        }

        if (AddressRow.Visibility == Visibility.Visible
            && !string.Equals(Url, _initialSnapshot.Url, StringComparison.OrdinalIgnoreCase)
            && !IsValidAddressUrl(Url))
        {
            AddressErrorText.Text = Strings.GetOr("enter-valid-url-or-ftp", "Enter a valid http(s) or ftp address.");
            AddressErrorText.Visibility = Visibility.Visible;
            UrlBox.Focus();
            return;
        }

        _confirmedDiscard = true;
        DialogResult = true;
    }

    private void OnWindowPreviewKeyDown(object sender, KeyEventArgs e)
    {
        if (e.Key == Key.Escape)
        {
            if (SourcePopup.IsOpen)
            {
                SourcePopup.IsOpen = false;
                e.Handled = true;
                return;
            }

            if (_isRenaming)
            {
                CancelRename();
                e.Handled = true;
                return;
            }

            e.Handled = true;
            if (ConfirmDiscardIfDirty())
            {
                Close();
            }
            return;
        }

        if (e.Key == Key.F2
            && CanRenameCurrentFile(_row.State)
            && !_isRenaming
            && Keyboard.FocusedElement is not TextBox and not PasswordBox)
        {
            StartRename();
            e.Handled = true;
            return;
        }

        if (e.Key == Key.Enter)
        {
            if (_isRenaming)
            {
                CommitRename(stayOpenOnError: true);
                e.Handled = true;
                return;
            }

            if (LoginNotice.Visibility == Visibility.Visible
                && (AuthUserBox.IsKeyboardFocusWithin || AuthPassBox.IsKeyboardFocusWithin))
            {
                ExecuteSignIn();
                e.Handled = true;
                return;
            }

            if (IsDirtyNow())
            {
                OnOk(this, new RoutedEventArgs());
                e.Handled = true;
            }
        }
    }

    protected override void OnClosing(CancelEventArgs e)
    {
        if (!_confirmedDiscard && DialogResult != true && IsDirtyNow())
        {
            if (!ConfirmDiscardIfDirty())
            {
                e.Cancel = true;
                return;
            }
        }

        _liveTimer.Stop();
        _hashCts?.Cancel();
        _hashCts?.Dispose();
        _hashCts = null;
        base.OnClosing(e);
    }

    private void OnLoaded(object sender, RoutedEventArgs e)
    {
        UpdateLocationElision();
        UpdateTechnicalUrlElision();
        UpdateSha256Elision();
    }

    private void OnWindowActivated(object? sender, EventArgs e)
    {
        RefreshState();
    }

    private void OnSourceInitialized(object? sender, EventArgs e)
    {
        var hwnd = new WindowInteropHelper(this).Handle;
        if (hwnd != IntPtr.Zero)
        {
            var work = WindowWorkArea.WorkAreaDips(hwnd);
            var maxHeight = ComputeMaxHeight(work.Height);
            MaxHeight = maxHeight;
            if (Height > maxHeight) Height = maxHeight;
        }

        RootLayout.UpdateLayout();
        WindowWorkArea.ClampIntoView(this, RootLayout, double.IsNaN(Width) ? 480 : Width);
    }

    private void OnWindowSizeChanged(object sender, SizeChangedEventArgs e)
    {
        if (_clampingIntoView || !IsLoaded || RootLayout is null) return;
        _clampingIntoView = true;
        try
        {
            var width = ActualWidth > 0 ? ActualWidth : (double.IsNaN(Width) ? 480 : Width);
            WindowWorkArea.ClampIntoView(this, RootLayout, width);
        }
        finally
        {
            _clampingIntoView = false;
        }
    }

    private void OnSha256TextSizeChanged(object sender, SizeChangedEventArgs e) => UpdateSha256Elision();

    private void UpdateLocationElision()
    {
        var displayPath = LocationDisplayPath(_savedPath, _row.State, File.Exists);
        LocationText.ToolTip = _savedPath;
        ElideTextBlock(LocationText, displayPath, pathMode: true);
    }

    private void UpdateTechnicalUrlElision() => ElideTextBlock(TechUrlText, FileInfoDialog.MaskSensitiveQuery(_row.Url));
    private void UpdateSha256Elision()
    {
        if (string.IsNullOrEmpty(_computedSha256)) return;
        ElideTextBlock(Sha256ResultText, _computedSha256);
    }

    private static void ElideTextBlock(TextBlock? target, string? fullText, bool pathMode = false)
    {
        if (target is null) return;
        if (string.IsNullOrWhiteSpace(fullText))
        {
            target.Text = "—";
            return;
        }

        var availWidth = target.ActualWidth > 0 ? target.ActualWidth - 2.0 : 0;
        if (availWidth <= 0)
        {
            target.Text = pathMode
                ? ElidePathSegments(fullText, 38, static s => s.Length)
                : FileInfoDialog.MiddleElide(fullText, 38);
            return;
        }

        try
        {
            var typeface = new Typeface(target.FontFamily, target.FontStyle, target.FontWeight, target.FontStretch);
            var fontSize = target.FontSize > 0 ? target.FontSize : 12.0;
            var pixelsPerDip = VisualTreeHelper.GetDpi(target).PixelsPerDip;
            if (pixelsPerDip <= 0) pixelsPerDip = 1.0;
            var formattingMode = TextOptions.GetTextFormattingMode(target);

            double Measure(string text)
            {
                var ft = new FormattedText(
                    text,
                    CultureInfo.CurrentCulture,
                    FlowDirection.LeftToRight,
                    typeface,
                    fontSize,
                    Brushes.Black,
                    null,
                    formattingMode,
                    pixelsPerDip);
                return ft.WidthIncludingTrailingWhitespace;
            }

            target.Text = pathMode
                ? ElidePathSegments(fullText, availWidth, Measure)
                : FileInfoDialog.MiddleElideByWidth(fullText, availWidth, Measure);
        }
        catch
        {
            target.Text = pathMode
                ? ElidePathSegments(fullText, 38, static s => s.Length)
                : FileInfoDialog.MiddleElide(fullText, 38);
        }
    }

    private static bool IsValidAddressUrl(string url) =>
        Uri.TryCreate(url, UriKind.Absolute, out var uri)
        && (uri.Scheme == Uri.UriSchemeHttp
            || uri.Scheme == Uri.UriSchemeHttps
            || FtpProtocol.IsFtp(uri))
        && uri.Host.Length > 0;

    private static bool IsNetworkErrorDiagnostic(string? diagnostic)
    {
        if (string.IsNullOrWhiteSpace(diagnostic)) return false;
        return diagnostic.Contains("refused", StringComparison.OrdinalIgnoreCase)
            || diagnostic.Contains("timed out", StringComparison.OrdinalIgnoreCase)
            || diagnostic.Contains("timeout", StringComparison.OrdinalIgnoreCase)
            || diagnostic.Contains("could not connect", StringComparison.OrdinalIgnoreCase)
            || diagnostic.Contains("name resolution", StringComparison.OrdinalIgnoreCase)
            || diagnostic.Contains("unreachable", StringComparison.OrdinalIgnoreCase);
    }

    private static string WithAccessKey(string text) =>
        text.Contains('_', StringComparison.Ordinal) ? text : "_" + text;

    private static string FormatDurationCompact(TimeSpan span) => ProgressFormat.FormatDurationShort(span);

    private static string HumanSize(long v) => v switch
    {
        >= 1L << 30 => $"{v / (double)(1L << 30):F2} GB",
        >= 1L << 20 => $"{v / (double)(1L << 20):F1} MB",
        >= 1L << 10 => $"{v / (double)(1L << 10):F1} KB",
        _ => $"{v} B"
    };

    private static string HumanRate(double bytesPerSecond) => bytesPerSecond switch
    {
        >= 1024d * 1024 * 1024 => $"{bytesPerSecond / (1024d * 1024 * 1024):F2} GB/s",
        >= 1024d * 1024 => $"{bytesPerSecond / (1024d * 1024):F1} MB/s",
        >= 1024d => $"{bytesPerSecond / 1024d:F1} KB/s",
        _ => $"{bytesPerSecond:F0} B/s"
    };

    private static string FileTypeIconPathData(string kind) => kind switch
    {
        "pdf" => "M 6,2 H 13 L 17,6 V 18 H 6 Z M 13,2 V 6 H 17 M 8.5,11 H 14.5 M 8.5,14 H 12.5",
        "document" or "presentation" or "spreadsheet" => "M 6,2 H 13 L 17,6 V 18 H 6 Z M 13,2 V 6 H 17 M 8.5,10 H 14.5 M 8.5,13 H 14.5 M 8.5,16 H 12",
        "text" => "M 6,2 H 13 L 17,6 V 18 H 6 Z M 13,2 V 6 H 17 M 8.5,10.5 H 14.5 M 8.5,14 H 14.5",
        "image" or "sticker" => "M 3,4 H 17 V 16 H 3 Z M 5.5,13 L 8.5,9.5 L 11,12 L 13,10 L 15,13 M 7,7.5 A 1,1 0 1 1 7.01,7.5",
        "video" => "M 3,4 H 17 V 16 H 3 Z M 8.5,7.5 L 13,10 L 8.5,12.5 Z",
        "audio" => "M 8,14.5 A 2,2 0 1 1 8,10.5 A 2,2 0 1 1 8,14.5 M 15,13.5 A 2,2 0 1 1 15,9.5 A 2,2 0 1 1 15,13.5 M 10,12.5 V 5 L 17,3.5 V 11.5",
        "archive" or "disc" => "M 3,5 H 17 V 16 H 3 Z M 3,8.5 H 17 M 10,5 V 16",
        "installer-windows" or "installer-mac" or "installer-linux" or "installer-android" => "M 4,4 H 16 V 16 H 4 Z M 7.5,8.5 L 10,11 L 12.5,8.5 M 10,6 V 11 M 7,13.5 H 13",
        "torrent" => "M 6,5 V 11 A 4,4 0 0 0 14,11 V 5 M 6,8 H 8.5 M 11.5,8 H 14",
        _ => "M 6,2 H 13 L 17,6 V 18 H 6 Z M 13,2 V 6 H 17"
    };
}
