using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Media;
using Gannet.Core.QrTransfer;
using Microsoft.Win32;

namespace Gannet.Shell;

/// <summary>
/// Pure import preview helpers for validated <see cref="DownloadTransferPayload"/> items.
/// </summary>
public static class QrImportPreview
{
    public static IReadOnlyList<DownloadTransferItem> Importable(DownloadTransferPayload payload)
    {
        if (payload is null || payload.Items is null || payload.Items.Count == 0)
        {
            return Array.Empty<DownloadTransferItem>();
        }

        return payload.Items
            .Where(item => item is not null && item.IsImportable)
            .ToList()
            .AsReadOnly();
    }

    public static string Describe(DownloadTransferItem item)
    {
        if (item is null)
        {
            return "";
        }

        string fileName = !string.IsNullOrWhiteSpace(item.SafeFileName)
            ? item.SafeFileName
            : (!string.IsNullOrWhiteSpace(item.FileName) ? item.FileName : "download");

        string host = ExtractHost(item.NormalizedUrl, item.Url);
        int warningCount = item.Warnings?.Count ?? 0;
        return $"{fileName} \u2014 {host} \u2014 {warningCount} warning(s)";
    }

    private static string ExtractHost(string? normalizedUrl, string? rawUrl)
    {
        if (TryHost(normalizedUrl, out string host) || TryHost(rawUrl, out host))
        {
            return host;
        }

        return "unknown host";
    }

    private static bool TryHost(string? url, out string host)
    {
        host = "";
        if (!string.IsNullOrWhiteSpace(url) &&
            Uri.TryCreate(url, UriKind.Absolute, out Uri? uri) &&
            !string.IsNullOrWhiteSpace(uri.Host))
        {
            host = uri.Host;
            return true;
        }

        return false;
    }
}

/// <summary>
/// Dialog for importing multi-QR transfer codes from pasted text or clean QR images.
/// Stages validated download items for selection without starting any downloads.
/// </summary>
internal sealed class QrTransferImportDialog : Window
{
    private sealed record SessionRow(string TransferId, string Display, bool IsComplete)
    {
        public override string ToString() => Display;
    }

    private readonly QrTransferReassembler _reassembler = new();
    private readonly List<(CheckBox Box, DownloadTransferItem Item)> _previewRows = new();

    private readonly TextBox _paste;
    private readonly ListBox _sessions;
    private readonly TextBlock _progress;
    private readonly PasswordBox _passphrase;
    private readonly Button _completeButton;
    private readonly StackPanel _preview;
    private readonly TextBlock _status;
    private readonly Button _confirmButton;

    public QrTransferImportDialog()
    {
        Title = "Import downloads from QR";
        AutomationProperties.SetAutomationId(this, "QrTransferImportDialog");
        AutomationProperties.SetName(this, "Import downloads from QR");

        Width = 560;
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

        var pasteLabel = new TextBlock { Text = "Paste one or more transfer codes, one per line" };
        AutomationProperties.SetAutomationId(pasteLabel, "QrImport_PasteLabel");
        AutomationProperties.SetName(pasteLabel, "Paste transfer codes instructions");

        _paste = new TextBox
        {
            AcceptsReturn = true,
            TextWrapping = TextWrapping.Wrap,
            VerticalScrollBarVisibility = ScrollBarVisibility.Auto,
            Height = 76,
            Margin = new Thickness(0, 4, 0, 8),
            Padding = new Thickness(6)
        };
        AutomationProperties.SetAutomationId(_paste, "QrImport_Paste");
        AutomationProperties.SetName(_paste, "Paste one or more transfer codes, one per line");

        var addPastedButton = MakeButton("Add pasted codes", "QrImport_AddPasted", "Add pasted codes", "DialogSecondaryButtonStyle");
        addPastedButton.Margin = new Thickness(0, 0, 8, 0);
        var openImageButton = MakeButton("Open QR image...", "QrImport_OpenImage", "Open QR image", "DialogSecondaryButtonStyle");

        var intakeRow = new StackPanel { Orientation = Orientation.Horizontal, Margin = new Thickness(0, 0, 0, 10) };
        intakeRow.Children.Add(addPastedButton);
        intakeRow.Children.Add(openImageButton);

        var sessionsLabel = new TextBlock { Text = "Transfer sessions" };
        AutomationProperties.SetAutomationId(sessionsLabel, "QrImport_SessionsLabel");
        AutomationProperties.SetName(sessionsLabel, "Transfer sessions");

        _sessions = new ListBox { Height = 78, Margin = new Thickness(0, 4, 0, 4) };
        AutomationProperties.SetAutomationId(_sessions, "QrImport_Sessions");
        AutomationProperties.SetName(_sessions, "Transfer sessions list");

        _progress = new TextBlock { Text = "No active transfer sessions.", Margin = new Thickness(0, 0, 0, 8) };
        AutomationProperties.SetAutomationId(_progress, "QrImport_Progress");
        AutomationProperties.SetName(_progress, "Transfer progress");

        var passLabel = new TextBlock { Text = "Passphrase (if encrypted)" };
        AutomationProperties.SetAutomationId(passLabel, "QrImport_PassphraseLabel");
        AutomationProperties.SetName(passLabel, "Passphrase");

        _passphrase = new PasswordBox { Margin = new Thickness(0, 4, 8, 0), Padding = new Thickness(6, 4, 6, 4), Width = 280 };
        AutomationProperties.SetAutomationId(_passphrase, "QrImport_Passphrase");
        AutomationProperties.SetName(_passphrase, "Passphrase");

        _completeButton = MakeButton("Complete transfer", "QrImport_Complete", "Complete transfer", "DialogSecondaryButtonStyle");
        _completeButton.IsEnabled = false;
        _completeButton.Margin = new Thickness(0, 4, 0, 0);

        var completeRow = new StackPanel { Orientation = Orientation.Horizontal, Margin = new Thickness(0, 0, 0, 10) };
        completeRow.Children.Add(_passphrase);
        completeRow.Children.Add(_completeButton);

        _preview = new StackPanel();
        AutomationProperties.SetAutomationId(_preview, "QrImport_Preview");
        AutomationProperties.SetName(_preview, "Transfer preview items");

        var previewScroller = new ScrollViewer
        {
            Content = _preview,
            MaxHeight = 140,
            VerticalScrollBarVisibility = ScrollBarVisibility.Auto,
            Margin = new Thickness(0, 0, 0, 8)
        };
        AutomationProperties.SetAutomationId(previewScroller, "QrImport_PreviewScroll");
        AutomationProperties.SetName(previewScroller, "Transfer preview");

        _status = new TextBlock { TextWrapping = TextWrapping.Wrap, Margin = new Thickness(0, 0, 0, 10) };
        AutomationProperties.SetAutomationId(_status, "QrImport_Status");
        AutomationProperties.SetName(_status, "Status");

        var cancelButton = MakeButton("Cancel", "QrImport_Cancel", "Cancel", "DialogSecondaryButtonStyle");
        cancelButton.IsCancel = true;
        cancelButton.Margin = new Thickness(0, 0, 8, 0);

        _confirmButton = MakeButton("Import selected", "QrImport_Confirm", "Import selected", "DialogPrimaryButtonStyle");
        _confirmButton.IsEnabled = false;
        _confirmButton.Click += (_, _) => { DialogResult = true; };

        var bottomRow = new StackPanel { Orientation = Orientation.Horizontal, HorizontalAlignment = HorizontalAlignment.Right };
        bottomRow.Children.Add(cancelButton);
        bottomRow.Children.Add(_confirmButton);

        var root = new StackPanel { Margin = new Thickness(20) };
        root.Children.Add(pasteLabel);
        root.Children.Add(_paste);
        root.Children.Add(intakeRow);
        root.Children.Add(sessionsLabel);
        root.Children.Add(_sessions);
        root.Children.Add(_progress);
        root.Children.Add(passLabel);
        root.Children.Add(completeRow);
        root.Children.Add(previewScroller);
        root.Children.Add(_status);
        root.Children.Add(bottomRow);
        CodeDialogFrame.Apply(this, root);

        addPastedButton.Click += (_, _) => AddPasted();
        openImageButton.Click += (_, _) => OpenImage();
        _completeButton.Click += (_, _) => CompleteSelectedTransfer();
        _sessions.SelectionChanged += (_, _) => UpdateSelectionProgress();
    }

    public IReadOnlyList<DownloadTransferItem> SelectedItems =>
        _previewRows
            .Where(entry => entry.Item.IsImportable && entry.Box.IsChecked == true)
            .Select(entry => entry.Item)
            .ToList()
            .AsReadOnly();

    private void AddPasted()
    {
        string raw = _paste.Text ?? "";
        string[] lines = raw.Split(['\r', '\n'], StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);
        if (lines.Length == 0)
        {
            _status.Text = "Paste one or more transfer codes first.";
            return;
        }

        int accepted = 0;
        int duplicates = 0;
        int rejected = 0;
        string? lastError = null;
        string? lastAcceptedId = null;

        foreach (string line in lines)
        {
            QrAcceptResult result = _reassembler.Accept(line);
            if (result.Accepted)
            {
                if (result.Duplicate)
                {
                    duplicates++;
                }
                else
                {
                    accepted++;
                }

                lastAcceptedId = result.Session?.TransferId ?? lastAcceptedId;
            }
            else
            {
                rejected++;
                lastError = FormatError(result.ErrorCode, result.Reason);
            }
        }

        RefreshSessions(lastAcceptedId);
        if (rejected == 0)
        {
            _paste.Clear();
            _status.Text = $"Accepted {accepted} part(s) ({duplicates} duplicate).";
        }
        else
        {
            _status.Text = $"Accepted {accepted}, rejected {rejected}. {lastError}";
        }
    }

    private void OpenImage()
    {
        var dialog = new OpenFileDialog
        {
            Title = "Open QR image",
            Filter = "QR images (*.png;*.jpg;*.jpeg)|*.png;*.jpg;*.jpeg"
        };
        if (dialog.ShowDialog(this) != true || string.IsNullOrWhiteSpace(dialog.FileName))
        {
            return;
        }

        if (!QrCodeImage.TryDecode(dialog.FileName, out string envelope, out string error))
        {
            _status.Text = error;
            return;
        }

        QrAcceptResult result = _reassembler.Accept(envelope);
        if (!result.Accepted)
        {
            _status.Text = FormatError(result.ErrorCode, result.Reason);
            return;
        }

        RefreshSessions(result.Session?.TransferId);
        _status.Text = result.Duplicate
            ? "QR image already added to this session."
            : "Added QR part from image.";
    }

    private void CompleteSelectedTransfer()
    {
        string? sessionId = (_sessions.SelectedItem as SessionRow)?.TransferId;
        if (string.IsNullOrEmpty(sessionId))
        {
            _status.Text = "Select a transfer session first.";
            return;
        }

        QrTransferReconstructionResult result = _reassembler.TryComplete(sessionId, _passphrase.Password);
        if (!result.Success || string.IsNullOrEmpty(result.PayloadJson))
        {
            _status.Text = FormatError(result.ErrorCode, result.Reason);
            RefreshSessions(sessionId);
            return;
        }

        DownloadTransferPayload payload;
        try
        {
            payload = DownloadTransferMapper.ParsePayload(result.PayloadJson);
        }
        catch (QrTransferException ex)
        {
            _status.Text = FormatError(ex.Code, ex.Message);
            RefreshSessions(null);
            return;
        }

        PopulatePreview(payload);
        RefreshSessions(null);

        int importableCount = QrImportPreview.Importable(payload).Count;
        string sensitiveNote = DownloadTransferMapper.ContainsSensitiveData(payload)
            ? " Includes credentials/cookies."
            : "";
        _status.Text = $"Ready to import {importableCount} of {payload.Items.Count} item(s).{sensitiveNote}";
    }

    private void PopulatePreview(DownloadTransferPayload payload)
    {
        _preview.Children.Clear();
        _previewRows.Clear();

        for (int i = 0; i < payload.Items.Count; i++)
        {
            DownloadTransferItem item = payload.Items[i];
            string label = item.IsImportable
                ? QrImportPreview.Describe(item)
                : $"{(string.IsNullOrWhiteSpace(item.SafeFileName) ? "item" : item.SafeFileName)} \u2014 rejected ({item.ErrorCode}: {item.Reason})";

            var box = new CheckBox
            {
                Content = label,
                IsEnabled = item.IsImportable,
                IsChecked = item.IsImportable,
                Margin = new Thickness(0, 2, 0, 2)
            };
            AutomationProperties.SetAutomationId(box, $"QrImport_Item_{i}");
            AutomationProperties.SetName(box, label);
            box.Checked += (_, _) => UpdateConfirmState();
            box.Unchecked += (_, _) => UpdateConfirmState();

            _preview.Children.Add(box);
            _previewRows.Add((box, item));
        }

        UpdateConfirmState();
    }

    private void RefreshSessions(string? preferredTransferId)
    {
        string? priorId = preferredTransferId ?? (_sessions.SelectedItem as SessionRow)?.TransferId;
        IReadOnlyList<QrTransferSessionSnapshot> snapshots = _reassembler.Sessions;

        _sessions.Items.Clear();
        SessionRow? toSelect = null;

        foreach (QrTransferSessionSnapshot snapshot in snapshots)
        {
            string prefix = snapshot.TransferId.Length >= 8 ? snapshot.TransferId[..8] : snapshot.TransferId;
            string missing = snapshot.MissingIndexes.Count == 0
                ? "complete"
                : $"missing [{string.Join(", ", snapshot.MissingIndexes)}]";
            string display = $"{prefix} \u2014 {snapshot.ReceivedCount}/{snapshot.PartCount} ({missing})";

            var row = new SessionRow(snapshot.TransferId, display, snapshot.IsComplete);
            _sessions.Items.Add(row);

            if (string.Equals(snapshot.TransferId, priorId, StringComparison.Ordinal))
            {
                toSelect = row;
            }
        }

        if (toSelect is not null)
        {
            _sessions.SelectedItem = toSelect;
        }
        else if (_sessions.Items.Count > 0)
        {
            _sessions.SelectedIndex = 0;
        }

        UpdateSelectionProgress();
    }

    private void UpdateSelectionProgress()
    {
        if (_sessions.SelectedItem is SessionRow row)
        {
            QrTransferSessionSnapshot? snapshot = _reassembler.GetSession(row.TransferId);
            if (snapshot is not null)
            {
                _progress.Text = snapshot.IsComplete
                    ? $"Session {row.TransferId[..Math.Min(8, row.TransferId.Length)]}: {snapshot.ReceivedCount}/{snapshot.PartCount} ready."
                    : $"Session {row.TransferId[..Math.Min(8, row.TransferId.Length)]}: {snapshot.ReceivedCount}/{snapshot.PartCount}, missing {snapshot.MissingIndexes.Count} part(s).";
                _completeButton.IsEnabled = snapshot.IsComplete;
                return;
            }
        }

        _progress.Text = "No active transfer sessions.";
        _completeButton.IsEnabled = false;
    }

    private void UpdateConfirmState()
    {
        _confirmButton.IsEnabled = _previewRows.Any(entry => entry.Item.IsImportable && entry.Box.IsChecked == true);
    }

    private static string FormatError(string? code, string? reason)
    {
        if (string.IsNullOrWhiteSpace(code))
        {
            return string.IsNullOrWhiteSpace(reason) ? "Operation failed." : reason;
        }

        return string.IsNullOrWhiteSpace(reason) ? code : $"{code}: {reason}";
    }

    private Button MakeButton(string text, string automationId, string automationName, string styleKey)
    {
        var button = new Button
        {
            Content = text,
            MinWidth = 84,
            Padding = new Thickness(12, 6, 12, 6)
        };
        AutomationProperties.SetAutomationId(button, automationId);
        AutomationProperties.SetName(button, automationName);
        DialogButtonStyles.TryApply(this, button, styleKey);
        return button;
    }
}
