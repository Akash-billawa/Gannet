using System;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Shapes;
using Gannet.Core.Engine;

namespace Gannet.Shell;

/// <summary>
/// Target classification for the confirmation deletion dialog.
/// Distinguishes between BitTorrent jobs (where payload vs .torrent/control metadata
/// separation is a core concept) and standard HTTP/direct file downloads.
/// </summary>
public enum DeleteTargetKind
{
    NormalDownload,
    Torrent,
    Mixed
}

/// <summary>
/// High-fidelity deletion confirmation dialog.
/// Follows native Windows system UI guidelines and Gannet's Liquid Glass pitch-black theme.
/// Provides dedicated, context-aware interfaces for:
///   1) Normal downloads (clear 2-choice deletion between disk deletion and list removal)
///   2) Torrent / BitTorrent tasks (3-choice deletion handling payload, .torrent metadata, and seeding state)
///   3) Mixed selections (comprehensive 3-choice handler)
/// </summary>
internal sealed class ConfirmDeleteDialog : Window
{
    public ConfirmDeleteDialog(int taskCount)
        : this(taskCount, DeleteTargetKind.NormalDownload)
    {
    }

    public ConfirmDeleteDialog(int taskCount, bool isTorrent)
        : this(taskCount, isTorrent ? DeleteTargetKind.Torrent : DeleteTargetKind.NormalDownload)
    {
    }

    public ConfirmDeleteDialog(int taskCount, DeleteTargetKind targetKind)
    {
        TargetKind = targetKind;

        // Window Title & Accessibility
        Title = targetKind switch
        {
            DeleteTargetKind.Torrent => taskCount == 1 ? "Remove torrent" : "Remove torrents",
            DeleteTargetKind.Mixed => "Remove downloads",
            _ => taskCount == 1 ? "Delete file from disk" : "Delete files from disk"
        };

        System.Windows.Automation.AutomationProperties.SetAutomationId(this, "ConfirmDeleteDialog");
        System.Windows.Automation.AutomationProperties.SetName(this, Title);
        Width = 540;
        SizeToContent = SizeToContent.Height;
        WindowStartupLocation = WindowStartupLocation.CenterOwner;
        ResizeMode = ResizeMode.NoResize;
        ShowInTaskbar = false;
        Background = new SolidColorBrush(Color.FromRgb(0x00, 0x00, 0x00));
        Foreground = ThemeBrush("TextPrimaryBrush");
        FontFamily = ThemeFont();
        FontSize = 13;

        // Apply Windows 11 DWM immersive dark mode and clamp to work area
        SourceInitialized += (_, _) =>
        {
            ThemeManager.ApplyWindowChrome(this, ThemeManager.CurrentTheme);
            var workArea = SystemParameters.WorkArea;
            if (Left + ActualWidth > workArea.Right) Left = Math.Max(workArea.Left, workArea.Right - ActualWidth - 16);
            if (Top + ActualHeight > workArea.Bottom) Top = Math.Max(workArea.Top, workArea.Bottom - ActualHeight - 16);
            if (Left < workArea.Left) Left = workArea.Left + 16;
            if (Top < workArea.Top) Top = workArea.Top + 16;
        };

        // Safe Cancel default
        Result = RowDeleteCleanupMode.Cancel;

        var outerContainer = new Border
        {
            Background = new SolidColorBrush(Color.FromRgb(0x00, 0x00, 0x00)),
            BorderBrush = new SolidColorBrush(Color.FromArgb(0x2E, 0xFF, 0xFF, 0xFF)),
            BorderThickness = new Thickness(1),
            Padding = new Thickness(24, 22, 24, 20)
        };

        var root = new Grid();
        root.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto }); // 0: Header
        root.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto }); // 1: Option Cards
        root.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto }); // 2: Divider
        root.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto }); // 3: Footer

        // --- HEADER SECTION ---
        var header = new Grid { Margin = new Thickness(0, 0, 0, 18) };
        header.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        header.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });

        var isTorrentOrMixed = targetKind is DeleteTargetKind.Torrent or DeleteTargetKind.Mixed;
        var badgeColor = isTorrentOrMixed
            ? Color.FromRgb(0xE7, 0xB4, 0x5C) // Amber for torrents
            : Color.FromRgb(0xF1, 0x7A, 0x82); // Crimson for file deletions

        var badge = new Border
        {
            Width = 44,
            Height = 44,
            CornerRadius = new CornerRadius(12),
            Background = new SolidColorBrush(Color.FromArgb(0x22, badgeColor.R, badgeColor.G, badgeColor.B)),
            BorderBrush = new SolidColorBrush(Color.FromArgb(0x44, badgeColor.R, badgeColor.G, badgeColor.B)),
            BorderThickness = new Thickness(1),
            VerticalAlignment = VerticalAlignment.Center,
            Margin = new Thickness(0, 0, 16, 0)
        };

        var headerIconPath = isTorrentOrMixed
            // Magnet / Torrent Glyph
            ? "M 4,4 V 11 C 4,15.4 7.6,19 12,19 C 16.4,19 20,15.4 20,11 V 4 M 4,8 H 8 M 16,8 H 20 M 8,4 V 11 C 8,13.2 9.8,15 12,15 C 14.2,15 16,13.2 16,11 V 4"
            // Trash Can Glyph
            : "M 3,6 H 21 M 19,6 V 20 C 19,21.1 18.1,22 17,22 H 7 C 5.9,22 5,21.1 5,20 V 6 M 8,6 V 4 C 8,2.9 8.9,2 10,2 H 14 C 15.1,2 16,2.9 16,4 V 6 M 10,11 V 17 M 14,11 V 17";

        var headerIcon = new Path
        {
            Data = Geometry.Parse(headerIconPath),
            Stroke = new SolidColorBrush(badgeColor),
            StrokeThickness = 1.6,
            StrokeLineJoin = PenLineJoin.Round,
            StrokeStartLineCap = PenLineCap.Round,
            StrokeEndLineCap = PenLineCap.Round,
            Width = 20,
            Height = 20,
            Stretch = Stretch.Uniform,
            HorizontalAlignment = HorizontalAlignment.Center,
            VerticalAlignment = VerticalAlignment.Center
        };
        badge.Child = headerIcon;
        Grid.SetColumn(badge, 0);
        header.Children.Add(badge);

        var headerTextStack = new StackPanel { VerticalAlignment = VerticalAlignment.Center };
        string titleText;
        string subtitleText;

        if (targetKind == DeleteTargetKind.Torrent)
        {
            titleText = taskCount == 1 ? "Remove torrent from the list?" : $"Remove {taskCount} torrents from the list?";
            subtitleText = "Choose what happens to the torrent data and files on disk. Nothing is deleted if you cancel.";
        }
        else if (targetKind == DeleteTargetKind.Mixed)
        {
            titleText = $"Remove {taskCount} downloads from the list?";
            subtitleText = "Your selection includes both files and torrents. Choose how files on disk should be handled.";
        }
        else
        {
            titleText = taskCount == 1 ? "Delete downloaded file from disk?" : $"Delete {taskCount} files from disk?";
            subtitleText = "Choose whether to delete the file permanently from your computer or keep it on disk.";
        }

        var questionTitle = new TextBlock
        {
            Text = titleText,
            FontSize = 16,
            FontWeight = FontWeights.SemiBold,
            TextWrapping = TextWrapping.Wrap,
            Foreground = new SolidColorBrush(Color.FromRgb(0xFF, 0xFF, 0xFF))
        };
        var subtitle = new TextBlock
        {
            Text = subtitleText,
            FontSize = 12.5,
            Foreground = new SolidColorBrush(Color.FromRgb(0xA9, 0xB1, 0xBD)),
            TextWrapping = TextWrapping.Wrap,
            Margin = new Thickness(0, 4, 0, 0)
        };
        headerTextStack.Children.Add(questionTitle);
        headerTextStack.Children.Add(subtitle);
        Grid.SetColumn(headerTextStack, 1);
        header.Children.Add(headerTextStack);

        Grid.SetRow(header, 0);
        root.Children.Add(header);

        // --- OPTION CARDS SECTION ---
        var actions = new StackPanel
        {
            Orientation = Orientation.Vertical,
            Margin = new Thickness(0, 0, 0, 4)
        };

        if (targetKind == DeleteTargetKind.NormalDownload)
        {
            // === NORMAL DOWNLOAD UI (2 Focused Choices) ===

            // 1. Delete file from disk (Destructive Crimson)
            var cardDeleteFile = CreateOptionCard(
                primaryText: taskCount == 1 ? "Delete file from disk" : $"Delete {taskCount} files from disk",
                descriptionText: "Permanently deletes the downloaded file from your computer and removes it from Gannet.",
                iconPathData: "M 3,6 H 21 M 19,6 V 20 C 19,21.1 18.1,22 17,22 H 7 C 5.9,22 5,21.1 5,20 V 6 M 8,6 V 4 C 8,2.9 8.9,2 10,2 H 14 C 15.1,2 16,2.9 16,4 V 6 M 10,11 V 17 M 14,11 V 17",
                accentColor: Color.FromRgb(0xF1, 0x7A, 0x82),
                automationId: "ConfirmDeleteYes",
                tooltip: "Permanently delete the downloaded file from disk and remove from the list",
                onClick: (_, _) =>
                {
                    Result = RowDeleteCleanupMode.PayloadAndControlFile;
                    DialogResult = true;
                });
            actions.Children.Add(cardDeleteFile);

            // 2. Keep file on disk - Remove from list only (Safe Emerald)
            var cardKeepFile = CreateOptionCard(
                primaryText: "Keep file on disk (Remove from list only)",
                descriptionText: "Removes the entry from Gannet. Your downloaded file remains untouched in your folder.",
                iconPathData: "M 22,19 C 22,20.1 21.1,21 20,21 H 4 C 2.9,21 2,20.1 2,19 V 5 C 2,3.9 2.9,3 4,3 H 9 L 11,6 H 20 C 21.1,6 22,6.9 22,8 Z M 9,14 L 11.5,16.5 L 16.5,11.5",
                accentColor: Color.FromRgb(0x6F, 0xD9, 0xB4),
                automationId: "ConfirmDeleteNeither",
                tooltip: "Remove from download list only; keep downloaded file safe on disk",
                onClick: (_, _) =>
                {
                    Result = RowDeleteCleanupMode.NeitherKeepAllFiles;
                    DialogResult = true;
                });
            actions.Children.Add(cardKeepFile);
        }
        else
        {
            // === TORRENT & MIXED DOWNLOAD UI (3 Complete Choices) ===

            // 1. Delete torrent and downloaded data (Destructive Crimson)
            var cardDeleteAll = CreateOptionCard(
                primaryText: targetKind == DeleteTargetKind.Torrent
                    ? (taskCount == 1 ? "Delete torrent & downloaded files" : $"Delete {taskCount} torrents & downloaded files")
                    : "Delete files & torrents from disk",
                descriptionText: "Permanently deletes all downloaded content, .torrent file, and resume state from disk.",
                iconPathData: "M 3,6 H 21 M 19,6 V 20 C 19,21.1 18.1,22 17,22 H 7 C 5.9,22 5,21.1 5,20 V 6 M 8,6 V 4 C 8,2.9 8.9,2 10,2 H 14 C 15.1,2 16,2.9 16,4 V 6 M 10,11 V 17 M 14,11 V 17",
                accentColor: Color.FromRgb(0xF1, 0x7A, 0x82),
                automationId: "ConfirmDeleteYes",
                tooltip: "Permanently delete the downloaded data, .torrent metadata, and resume control file",
                onClick: (_, _) =>
                {
                    Result = RowDeleteCleanupMode.PayloadAndControlFile;
                    DialogResult = true;
                });
            actions.Children.Add(cardDeleteAll);

            // 2. Delete .torrent / control file only (Amber)
            var cardControlOnly = CreateOptionCard(
                primaryText: "Delete .torrent & resume state only",
                descriptionText: "Keeps all downloaded payload files on disk; only deletes the .torrent descriptor and seeding progress.",
                iconPathData: "M 14,2 H 6 C 4.9,2 4,2.9 4,4 V 20 C 4,21.1 4.9,22 6,22 H 18 C 19.1,22 20,21.1 20,20 V 8 Z M 14,2 V 8 H 20 M 16,13 H 8 M 16,17 H 8 M 10,9 H 8",
                accentColor: Color.FromRgb(0xE7, 0xB4, 0x5C),
                automationId: "ConfirmDeleteControlFileOnly",
                tooltip: "Delete only the .torrent file and resume state; the downloaded files stay intact on disk",
                onClick: (_, _) =>
                {
                    Result = RowDeleteCleanupMode.ControlFileOnly;
                    DialogResult = true;
                });
            actions.Children.Add(cardControlOnly);

            // 3. Keep all files on disk - Remove from list only (Safe Emerald)
            var cardKeepFiles = CreateOptionCard(
                primaryText: "Keep all files (Remove from list only)",
                descriptionText: "Stops seeding and removes from Gannet. All downloaded files and .torrent files remain on disk.",
                iconPathData: "M 22,19 C 22,20.1 21.1,21 20,21 H 4 C 2.9,21 2,20.1 2,19 V 5 C 2,3.9 2.9,3 4,3 H 9 L 11,6 H 20 C 21.1,6 22,6.9 22,8 Z M 9,14 L 11.5,16.5 L 16.5,11.5",
                accentColor: Color.FromRgb(0x6F, 0xD9, 0xB4),
                automationId: "ConfirmDeleteNeither",
                tooltip: "Remove from the list only; every file stays safe on disk",
                onClick: (_, _) =>
                {
                    Result = RowDeleteCleanupMode.NeitherKeepAllFiles;
                    DialogResult = true;
                });
            actions.Children.Add(cardKeepFiles);
        }

        Grid.SetRow(actions, 1);
        root.Children.Add(actions);

        // --- DIVIDER ---
        var divider = new Border
        {
            Height = 1,
            Background = new SolidColorBrush(Color.FromArgb(0x1F, 0xFF, 0xFF, 0xFF)),
            Margin = new Thickness(0, 8, 0, 14)
        };
        Grid.SetRow(divider, 2);
        root.Children.Add(divider);

        // --- FOOTER BUTTONS ---
        var footer = new StackPanel
        {
            Orientation = Orientation.Horizontal,
            HorizontalAlignment = HorizontalAlignment.Right
        };

        var cancelBtn = MakeGlassButton("Cancel", "ConfirmDeleteNo", "Close without making any changes (safe)");
        cancelBtn.IsCancel = true;
        cancelBtn.IsDefault = true; // Enter and Esc safely cancel
        footer.Children.Add(cancelBtn);

        Grid.SetRow(footer, 3);
        root.Children.Add(footer);

        outerContainer.Child = root;
        Content = outerContainer;
    }

    /// <summary>Which 3-choice action the operator picked; Cancel = zero action.</summary>
    public RowDeleteCleanupMode Result { get; private set; }

    /// <summary>Target classification for this dialog instance.</summary>
    public DeleteTargetKind TargetKind { get; }

    private static Button CreateOptionCard(
        string primaryText,
        string descriptionText,
        string iconPathData,
        Color accentColor,
        string automationId,
        string tooltip,
        RoutedEventHandler onClick)
    {
        var button = new Button
        {
            HorizontalAlignment = HorizontalAlignment.Stretch,
            HorizontalContentAlignment = HorizontalAlignment.Stretch,
            Margin = new Thickness(0, 0, 0, 8),
            Cursor = Cursors.Hand,
            FocusVisualStyle = null
        };

        System.Windows.Automation.AutomationProperties.SetAutomationId(button, automationId);
        System.Windows.Automation.AutomationProperties.SetName(button, primaryText);
        if (!string.IsNullOrWhiteSpace(tooltip))
        {
            button.ToolTip = tooltip;
        }

        var normalBorder = new SolidColorBrush(Color.FromArgb(0x28, 0xFF, 0xFF, 0xFF));
        var hoverBorder = new SolidColorBrush(Color.FromArgb(0x88, accentColor.R, accentColor.G, accentColor.B));
        var normalBg = new SolidColorBrush(Color.FromRgb(0x00, 0x00, 0x00));
        var hoverBg = new SolidColorBrush(Color.FromArgb(0x14, 0xFF, 0xFF, 0xFF));

        var cardBorder = new Border
        {
            Background = normalBg,
            BorderBrush = normalBorder,
            BorderThickness = new Thickness(1),
            CornerRadius = new CornerRadius(10),
            Padding = new Thickness(14, 11, 14, 11)
        };

        var grid = new Grid();
        grid.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        grid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
        grid.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });

        // Icon badge
        var badge = new Border
        {
            Width = 36,
            Height = 36,
            CornerRadius = new CornerRadius(9),
            Background = new SolidColorBrush(Color.FromArgb(0x20, accentColor.R, accentColor.G, accentColor.B)),
            BorderBrush = new SolidColorBrush(Color.FromArgb(0x40, accentColor.R, accentColor.G, accentColor.B)),
            BorderThickness = new Thickness(1),
            VerticalAlignment = VerticalAlignment.Center,
            Margin = new Thickness(0, 0, 14, 0)
        };
        var icon = new Path
        {
            Data = Geometry.Parse(iconPathData),
            Stroke = new SolidColorBrush(accentColor),
            StrokeThickness = 1.6,
            StrokeLineJoin = PenLineJoin.Round,
            StrokeStartLineCap = PenLineCap.Round,
            StrokeEndLineCap = PenLineCap.Round,
            Width = 18,
            Height = 18,
            Stretch = Stretch.Uniform,
            HorizontalAlignment = HorizontalAlignment.Center,
            VerticalAlignment = VerticalAlignment.Center
        };
        badge.Child = icon;
        Grid.SetColumn(badge, 0);
        grid.Children.Add(badge);

        // Text Stack
        var textStack = new StackPanel { VerticalAlignment = VerticalAlignment.Center };
        var primaryLabel = new TextBlock
        {
            Text = primaryText,
            FontSize = 13.5,
            FontWeight = FontWeights.SemiBold,
            Foreground = new SolidColorBrush(Color.FromRgb(0xFF, 0xFF, 0xFF))
        };
        var descLabel = new TextBlock
        {
            Text = descriptionText,
            FontSize = 11.5,
            Foreground = new SolidColorBrush(Color.FromRgb(0xA9, 0xB1, 0xBD)),
            TextWrapping = TextWrapping.Wrap,
            Margin = new Thickness(0, 3, 0, 0)
        };
        textStack.Children.Add(primaryLabel);
        textStack.Children.Add(descLabel);
        Grid.SetColumn(textStack, 1);
        grid.Children.Add(textStack);

        // Chevron arrow
        var chevron = new TextBlock
        {
            Text = "›",
            FontSize = 20,
            FontWeight = FontWeights.Light,
            Foreground = new SolidColorBrush(Color.FromArgb(0x55, 0xFF, 0xFF, 0xFF)),
            VerticalAlignment = VerticalAlignment.Center,
            Margin = new Thickness(10, 0, 0, 0)
        };
        Grid.SetColumn(chevron, 2);
        grid.Children.Add(chevron);

        cardBorder.Child = grid;

        // Custom template to prevent default Windows button chrome
        var template = new ControlTemplate(typeof(Button));
        var presenter = new FrameworkElementFactory(typeof(ContentPresenter));
        presenter.SetValue(ContentPresenter.HorizontalAlignmentProperty, HorizontalAlignment.Stretch);
        presenter.SetValue(ContentPresenter.VerticalAlignmentProperty, VerticalAlignment.Center);
        template.VisualTree = presenter;
        button.Template = template;
        button.Content = cardBorder;

        // Interactive hover & focus glow
        button.MouseEnter += (_, _) =>
        {
            cardBorder.Background = hoverBg;
            cardBorder.BorderBrush = hoverBorder;
            chevron.Foreground = new SolidColorBrush(accentColor);
        };
        button.MouseLeave += (_, _) =>
        {
            cardBorder.Background = normalBg;
            cardBorder.BorderBrush = normalBorder;
            chevron.Foreground = new SolidColorBrush(Color.FromArgb(0x55, 0xFF, 0xFF, 0xFF));
        };
        button.GotFocus += (_, _) =>
        {
            cardBorder.Background = hoverBg;
            cardBorder.BorderBrush = hoverBorder;
            chevron.Foreground = new SolidColorBrush(accentColor);
        };
        button.LostFocus += (_, _) =>
        {
            cardBorder.Background = normalBg;
            cardBorder.BorderBrush = normalBorder;
            chevron.Foreground = new SolidColorBrush(Color.FromArgb(0x55, 0xFF, 0xFF, 0xFF));
        };

        button.Click += onClick;
        return button;
    }

    private static Button MakeGlassButton(string text, string automationId, string tooltip)
    {
        var button = new Button
        {
            MinWidth = 100,
            Height = 34,
            Cursor = Cursors.Hand,
            FocusVisualStyle = null
        };

        System.Windows.Automation.AutomationProperties.SetAutomationId(button, automationId);
        System.Windows.Automation.AutomationProperties.SetName(button, text);
        button.ToolTip = tooltip;

        var normalBorder = new SolidColorBrush(Color.FromArgb(0x35, 0xFF, 0xFF, 0xFF));
        var hoverBorder = new SolidColorBrush(Color.FromArgb(0x66, 0xFF, 0xFF, 0xFF));
        var normalBg = new SolidColorBrush(Color.FromRgb(0x00, 0x00, 0x00));
        var hoverBg = new SolidColorBrush(Color.FromArgb(0x18, 0xFF, 0xFF, 0xFF));

        var border = new Border
        {
            Background = normalBg,
            BorderBrush = normalBorder,
            BorderThickness = new Thickness(1),
            CornerRadius = new CornerRadius(8),
            Padding = new Thickness(18, 0, 18, 0)
        };

        var label = new TextBlock
        {
            Text = text,
            FontSize = 13,
            FontWeight = FontWeights.Medium,
            Foreground = new SolidColorBrush(Color.FromRgb(0xFF, 0xFF, 0xFF)),
            HorizontalAlignment = HorizontalAlignment.Center,
            VerticalAlignment = VerticalAlignment.Center
        };
        border.Child = label;

        var template = new ControlTemplate(typeof(Button));
        var presenter = new FrameworkElementFactory(typeof(ContentPresenter));
        // Stretch, not Center: the button already carries MinWidth/Height, and a
        // centred presenter shrank the painted chrome to the label's own size,
        // leaving the dialog's Cancel button a small pill beside full-size
        // buttons in every other modal. The label inside the border stays centred.
        presenter.SetValue(ContentPresenter.HorizontalAlignmentProperty, HorizontalAlignment.Stretch);
        presenter.SetValue(ContentPresenter.VerticalAlignmentProperty, VerticalAlignment.Stretch);
        template.VisualTree = presenter;
        button.Template = template;
        button.Content = border;

        button.MouseEnter += (_, _) =>
        {
            border.Background = hoverBg;
            border.BorderBrush = hoverBorder;
        };
        button.MouseLeave += (_, _) =>
        {
            border.Background = normalBg;
            border.BorderBrush = normalBorder;
        };
        button.GotFocus += (_, _) =>
        {
            border.Background = hoverBg;
            border.BorderBrush = hoverBorder;
        };
        button.LostFocus += (_, _) =>
        {
            border.Background = normalBg;
            border.BorderBrush = normalBorder;
        };

        return button;
    }

    private static Brush ThemeBrush(string key) => ThemeManager.GetBrush(key);

    private static FontFamily ThemeFont() =>
        Application.Current?.TryFindResource("UiFontFamily") as FontFamily ?? new FontFamily("Segoe UI");
}
