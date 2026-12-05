using System;
using System.Windows;
using Gannet.Core.Settings;
using Gannet.Shell.ViewModels;

namespace Gannet.Shell.Views;

public partial class ProfilesView : Window
{
    private readonly ProfilesViewModel _vm;
    private readonly Func<string, ProfileSwitchResult>? _switcher;

    public ProfilesView(ProfileStore store, Func<string, ProfileSwitchResult>? switcher = null)
    {
        InitializeComponent();
        _vm = new ProfilesViewModel(store);
        _switcher = switcher;
        DataContext = _vm;
        Grid.ItemsSource = _vm.Profiles;
        _vm.Load();
        StatusText.Text = _vm.Status;
    }

    private void OnRefresh(object sender, RoutedEventArgs e)
    {
        _vm.Load();
        StatusText.Text = _vm.Status;
    }

    private void OnPreview(object sender, RoutedEventArgs e)
    {
        if (Grid.SelectedItem is not ProfileRow row)
        {
            PreviewText.Text = "Select a profile row first.";
            return;
        }
        PreviewText.Text = _vm.PreviewSwitch(row.Id);
        StatusText.Text = _vm.Status;
    }

    private void OnSwitch(object sender, RoutedEventArgs e)
    {
        if (_switcher is null)
        {
            PreviewText.Text = "Switching is unavailable in this context.";
            return;
        }
        if (Grid.SelectedItem is not ProfileRow row)
        {
            PreviewText.Text = "Select a profile row first.";
            return;
        }
        try
        {
            var result = _switcher(row.Id);
            PreviewText.Text = result.Allowed
                ? $"Switched to {row.Name}: applied={result.Applied}, deferred={result.Deferred}, skipped={result.Skipped}, failed={result.Failed}."
                : $"Switch refused: {result.Reason}";
            _vm.Load();
            StatusText.Text = _vm.Status;
        }
        catch (Exception ex)
        {
            PreviewText.Text = "Switch failed: " + ex.Message;
        }
    }

    private void OnClose(object sender, RoutedEventArgs e) => Close();
}
