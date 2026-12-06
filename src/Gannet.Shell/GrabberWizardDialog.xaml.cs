using System.IO;
using System.Windows;
using System.Windows.Controls;
using Gannet.Core.Grabber;
using Microsoft.Win32;

namespace Gannet.Shell;

/// <summary>
/// Four-step Site Grabber wizard. Step 1 sets the start page, project name,
/// template and HTTP credentials; step 2 the output layout; step 3 the page
/// exploration limits and filters; step 4 the downloaded-file filters. The
/// collected GrabberProject is appended to settings.json on Finish.
/// </summary>
public partial class GrabberWizardDialog : Window
{
    private readonly AppSettings _settings;
    private int _step;
    private bool _initialized;

    public GrabberProject? Project { get; private set; }

    public GrabberWizardDialog(AppSettings settings)
    {
        _settings = settings;
        InitializeComponent();
        MinSizeBox.Text = "0";
        MaxSizeBox.Text = "0";

        CategoryBox.ItemsSource = new[] { CategoryTaxonomy.General }
            .Concat(CategoryTaxonomy.All)
            .Select(category => category.Name)
            .ToList();
        var levels = Enumerable.Range(0, 11).Select(level => level.ToString()).ToList();
        CurrentLevelsBox.ItemsSource = levels;
        OtherLevelsBox.ItemsSource = levels;

        FolderBox.Text = settings.DefaultDirectory;
        CategoryBox.SelectedIndex = 0;
        TemplateBox.SelectedIndex = 0;

        RelativeCheck.Checked += OnRelativeChanged;
        RelativeCheck.Unchecked += OnRelativeChanged;

        _initialized = true;
        ApplyTemplate("all-files");
        UpdateStepUi();
    }

    // Scripted verification fills representative values and jumps steps
    // without walking the interactive Next/Finish path (which would persist
    // a project into the user's settings).
    internal void SmokeConfigure(string startUrl, string projectName)
    {
        StartUrlBox.Text = startUrl;
        ProjectNameBox.Text = projectName;
        TemplateBox.SelectedIndex = 5;
        LoginUserBox.Text = "demo";
        LoginPasswordBox.Password = "secret";
    }

    internal void SmokeGoToStep(int step)
    {
        _step = Math.Clamp(step, 0, 3);
        UpdateStepUi();
    }

    private void OnClose(object sender, RoutedEventArgs e)
    {
        DialogResult = false;
        Close();
    }

    private void OnNext(object sender, RoutedEventArgs e)
    {
        if (!ValidateStep(_step)) return;
        if (_step >= 3) return;
        _step++;
        UpdateStepUi();
    }

    private void OnBack(object sender, RoutedEventArgs e)
    {
        if (_step <= 0) return;
        _step--;
        UpdateStepUi();
    }

    private void OnFinish(object sender, RoutedEventArgs e)
    {
        if (!ValidateStep(3)) return;
        if (!ValidateStep(1))
        {
            _step = 1;
            UpdateStepUi();
            return;
        }
        if (!ValidateStep(0))
        {
            _step = 0;
            UpdateStepUi();
            return;
        }

        GrabberProject project;
        try
        {
            project = BuildProject();
        }
        catch (Exception ex)
        {
            ErrorLabel.Text = ex.Message;
            return;
        }

        _settings.GrabberProjects.Add(project);
        try
        {
            _settings.Save();
        }
        catch (Exception ex)
        {
            _settings.GrabberProjects.Remove(project);
            ErrorLabel.Text = $"Could not save the project: {ex.Message}";
            return;
        }

        Project = project;
        DialogResult = true;
    }

    private GrabberProject BuildProject()
    {
        var saveMode = OneCategoryRadio.IsChecked == true
            ? "category"
            : PerCategoryRadio.IsChecked == true
                ? "per-category"
                : "folder";

        return new GrabberProject
        {
            Name = GrabberProjectStore.UniqueName(_settings.GrabberProjects, ProjectNameBox.Text),
            StartUrl = GrabberCrawler.NormalizeStartUrl(StartUrlBox.Text),
            Template = SelectedTemplateKey(),
            LoginUser = LoginUserBox.Text.Trim(),
            LoginPassword = LoginPasswordBox.Password,
            SaveMode = saveMode,
            SaveDirectory = saveMode == "folder"
                ? FolderBox.Text.Trim()
                : _settings.DefaultDirectory,
            SaveCategory = saveMode == "category"
                ? CategoryBox.SelectedItem as string ?? ""
                : "",
            UseRelativeSubfolders = RelativeCheck.IsChecked == true,
            ConvertLinksForOffline = OfflineCheck.IsChecked == true,
            OverwriteExisting = OverwriteCheck.IsChecked == true,
            AddCheckedToMainList = AddCheckedCheck.IsChecked == true,
            CurrentSiteLevels = SelectedLevel(CurrentLevelsBox),
            OtherSiteLevels = SelectedLevel(OtherLevelsBox),
            ExploreSubdomains = ExploreSubdomainsCheck.IsChecked == true,
            DontExploreParents = DontExploreParentsCheck.IsChecked == true,
            IgnorePopupWindows = IgnorePopupsCheck.IsChecked == true,
            RespectRobots = RespectRobotsCheck.IsChecked == true,
            PageInclude = ParseLines(PageIncludeBox.Text),
            PageExclude = ParseLines(PageExcludeBox.Text),
            FileInclude = ParseMasks(FileIncludeBox.Text),
            FileExclude = ParseMasks(FileExcludeBox.Text),
            DownloadUrlInclude = ParseLines(UrlIncludeBox.Text),
            DownloadUrlExclude = ParseLines(UrlExcludeBox.Text),
            SameSiteFilesOnly = SameSiteCheck.IsChecked == true,
            HideDuplicates = HideDuplicatesCheck.IsChecked == true,
            StartAllMatched = StartAllCheck.IsChecked == true,
            MinFileSize = ParseKb(MinSizeBox.Text),
            MaxFileSize = ParseKb(MaxSizeBox.Text),
            MaxPages = 1000,
            MaxFiles = 10_000,
            MaxConcurrentRequests = 4,
            RequestDelayMs = 100
        };
    }

    private bool ValidateStep(int step)
    {
        ErrorLabel.Text = "";
        if (step == 0)
        {
            try
            {
                _ = GrabberCrawler.NormalizeStartUrl(StartUrlBox.Text);
            }
            catch (Exception ex)
            {
                ErrorLabel.Text = ex.Message;
                StartUrlBox.Focus();
                return false;
            }
            if (string.IsNullOrWhiteSpace(ProjectNameBox.Text))
            {
                ErrorLabel.Text = Strings.Get("gw-err-project-name");
                ProjectNameBox.Focus();
                return false;
            }
            return true;
        }

        if (step == 1)
        {
            if (FolderRadio.IsChecked == true && string.IsNullOrWhiteSpace(FolderBox.Text))
            {
                ErrorLabel.Text = Strings.Get("gw-err-folder");
                FolderBox.Focus();
                return false;
            }
            if (OneCategoryRadio.IsChecked == true && CategoryBox.SelectedItem is not string)
            {
                ErrorLabel.Text = Strings.Get("gw-err-category");
                CategoryBox.Focus();
                return false;
            }
            return true;
        }

        if (step == 3 && !ValidateSizeRange())
        {
            return false;
        }
        return true;
    }

    internal enum SizeRangeField
    {
        None,
        Min,
        Max
    }

    internal static bool TryValidateSizeRange(
        string? minText,
        string? maxText,
        out string? errorKey,
        out SizeRangeField focusField)
    {
        if (!TryParseKb(minText, out var minimum))
        {
            errorKey = "gw-err-min-size";
            focusField = SizeRangeField.Min;
            return false;
        }
        if (!TryParseKb(maxText, out var maximum))
        {
            errorKey = "gw-err-max-size";
            focusField = SizeRangeField.Max;
            return false;
        }
        if (minimum > 0 && maximum > 0 && minimum > maximum)
        {
            errorKey = "gw-err-min-gt-max";
            focusField = SizeRangeField.Min;
            return false;
        }
        errorKey = null;
        focusField = SizeRangeField.None;
        return true;
    }

    private bool ValidateSizeRange()
    {
        if (TryValidateSizeRange(MinSizeBox.Text, MaxSizeBox.Text, out var errorKey, out var focusField))
        {
            return true;
        }

        ErrorLabel.Text = Strings.Get(errorKey!);
        if (focusField == SizeRangeField.Max)
        {
            MaxSizeBox.Focus();
        }
        else
        {
            MinSizeBox.Focus();
        }
        return false;
    }

    private void UpdateStepUi()
    {
        Step1Panel.Visibility = _step == 0 ? Visibility.Visible : Visibility.Collapsed;
        Step2Panel.Visibility = _step == 1 ? Visibility.Visible : Visibility.Collapsed;
        Step3Panel.Visibility = _step == 2 ? Visibility.Visible : Visibility.Collapsed;
        Step4Panel.Visibility = _step == 3 ? Visibility.Visible : Visibility.Collapsed;
        StepsList.SelectedIndex = _step;
        BackButton.IsEnabled = _step > 0;
        NextButton.Visibility = _step < 3 ? Visibility.Visible : Visibility.Collapsed;
        FinishButton.Visibility = _step == 3 ? Visibility.Visible : Visibility.Collapsed;
        NextButton.IsDefault = _step < 3;
        FinishButton.IsDefault = _step == 3;
        StepLabel.Text = _step switch
        {
            0 => Strings.Format("gw-step-x-of-4", 1, Strings.Get("gw-step-1")),
            1 => Strings.Format("gw-step-x-of-4", 2, Strings.Get("gw-step-2")),
            2 => Strings.Format("gw-step-x-of-4", 3, Strings.Get("gw-step-3")),
            _ => Strings.Format("gw-step-x-of-4", 4, Strings.Get("gw-step-4"))
        };
        ErrorLabel.Text = "";
    }

    private void OnTemplateChanged(object sender, SelectionChangedEventArgs e)
    {
        if (!_initialized) return;
        ApplyTemplate(SelectedTemplateKey());
    }

    private void ApplyTemplate(string key)
    {
        var template = key switch
        {
            "pictures" => GrabberTemplate.Pictures,
            "video" => GrabberTemplate.Video,
            "audio" => GrabberTemplate.Audio,
            "documents" => GrabberTemplate.Documents,
            "whole-site" => GrabberTemplate.WholeSite,
            _ => GrabberTemplate.AllFiles
        };
        var preset = new GrabberProject();
        preset.ApplyTemplate(template);

        FileIncludeBox.Text = string.Join(Environment.NewLine, preset.FileInclude);
        FileExcludeBox.Text = string.Join(Environment.NewLine, preset.FileExclude);
        RelativeCheck.IsChecked = preset.UseRelativeSubfolders;
        OfflineCheck.IsChecked = preset.ConvertLinksForOffline;
        OfflineCheck.IsEnabled = template is GrabberTemplate.AllFiles or GrabberTemplate.WholeSite;

        CurrentLevelsBox.SelectedItem = template switch
        {
            GrabberTemplate.WholeSite => "10",
            GrabberTemplate.AllFiles => "2",
            _ => "1"
        };
        OtherLevelsBox.SelectedItem = template == GrabberTemplate.WholeSite ? "1" : "0";
        UpdateDependentUi();
    }

    private void OnSaveModeChanged(object sender, RoutedEventArgs e)
    {
        if (!_initialized) return;
        UpdateDependentUi();
    }

    private void OnRelativeChanged(object sender, RoutedEventArgs e)
    {
        if (!_initialized) return;
        UpdateDependentUi();
    }

    private void UpdateDependentUi()
    {
        var folder = FolderRadio.IsChecked == true;
        FolderBox.IsEnabled = folder;
        BrowseButton.IsEnabled = folder;
        CategoryBox.IsEnabled = OneCategoryRadio.IsChecked == true;

        var duplicatesAllowed = RelativeCheck.IsChecked != true;
        HideDuplicatesCheck.IsEnabled = duplicatesAllowed;
        if (!duplicatesAllowed) HideDuplicatesCheck.IsChecked = false;
    }

    private void OnBrowseFolder(object sender, RoutedEventArgs e)
    {
        var initial = Directory.Exists(FolderBox.Text)
            ? FolderBox.Text
            : _settings.DefaultDirectory;
        var dialog = new OpenFolderDialog
        {
            Title = Strings.Get("gw-browse-title"),
            InitialDirectory = initial
        };
        if (dialog.ShowDialog(this) == true)
        {
            FolderBox.Text = dialog.FolderName;
        }
    }

    private void OnStartUrlLostFocus(object sender, RoutedEventArgs e)
    {
        if (string.IsNullOrWhiteSpace(ProjectNameBox.Text))
        {
            ProjectNameBox.Text = GrabberProjectStore.SuggestName(StartUrlBox.Text);
        }
    }

    private string SelectedTemplateKey()
        => (TemplateBox.SelectedItem as ComboBoxItem)?.Tag?.ToString() ?? "all-files";

    private static int SelectedLevel(ComboBox box)
        => int.TryParse(box.SelectedItem as string ?? box.Text, out var level)
            ? Math.Clamp(level, 0, 10)
            : 0;

    private static List<string> ParseLines(string? text)
        => (text ?? "")
            .Split(new[] { '\r', '\n' }, StringSplitOptions.RemoveEmptyEntries)
            .Select(line => line.Trim())
            .Where(line => line.Length > 0)
            .Distinct(StringComparer.OrdinalIgnoreCase)
            .ToList();

    private static List<string> ParseMasks(string? text)
        => (text ?? "")
            .Split(new[] { '\r', '\n', ',' }, StringSplitOptions.RemoveEmptyEntries)
            .Select(mask => mask.Trim())
            .Where(mask => mask.Length > 0)
            .Distinct(StringComparer.OrdinalIgnoreCase)
            .ToList();

    internal static bool TryParseKb(string? text, out long bytes)
    {
        bytes = 0;
        var value = (text ?? "").Trim();
        if (value.Length == 0) return true;
        if (!long.TryParse(value, out var kilobytes) || kilobytes < 0) return false;
        if (kilobytes > long.MaxValue / 1024) return false;
        bytes = kilobytes * 1024;
        return true;
    }

    internal static long ParseKb(string? text)
        => TryParseKb(text, out var bytes) ? bytes : 0;
}
