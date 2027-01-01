using System;
using System.Diagnostics;
using System.IO;
using System.Windows;
using Gannet.Core.Engine;
using Gannet.Core.Processes;
using Gannet.Core.Resolver;
using Gannet.Shell.ViewModels;

namespace Gannet.Shell.Views;

// TASK 0.73 (R8): host for the resolver card. The resolver instance is owned by
// the Shell ResolverService (under the active ProfileRoot) so all state is
// disposable-profile-scoped in test mode.
public partial class ResolverCardWindow : Window
{
    private readonly ResolverCardViewModel _vm;
    private readonly string _downloadDir;

    public ResolverCardWindow(MagnetResolver resolver, string downloadDir)
    {
        InitializeComponent();
        _downloadDir = downloadDir;
        _vm = new ResolverCardViewModel(resolver, downloadDir);
        Grid.ItemsSource = _vm.Rows;
        _vm.Refresh();
        StatusText.Text = _vm.Status;
    }

    private Gannet.Core.Engine.TorrentLinkFollowMode SelectedMode => FollowModeCombo.SelectedIndex switch
    {
        0 => TorrentLinkFollowMode.Payload,
        1 => TorrentLinkFollowMode.TorrentFileOnly,
        _ => TorrentLinkFollowMode.PayloadInMemory
    };

    private ResolverRowViewModel? Selected => Grid.SelectedItem as ResolverRowViewModel;

    private void OnResolve(object sender, RoutedEventArgs e)
    {
        StatusText.Text = _vm.Resolve(InputBox.Text, SelectedMode);
    }

    private void OnRetry(object sender, RoutedEventArgs e)
    {
        if (Selected is null) { StatusText.Text = "Select an attempt first."; return; }
        StatusText.Text = _vm.Retry(Selected.ReaadmIdFull);
    }

    private void OnContinue(object sender, RoutedEventArgs e)
    {
        if (Selected is null) { StatusText.Text = "Select an attempt first."; return; }
        StatusText.Text = _vm.ContinueWithoutCache(Selected.ReaadmIdFull);
    }

    private void OnTimeout(object sender, RoutedEventArgs e)
    {
        if (Selected is null) { StatusText.Text = "Select an attempt first."; return; }
        _vm.FireTimeout(Selected.ReaadmIdFull);
        StatusText.Text = "Deadline fired; state = Parked.";
    }

    private void OnOpenFolder(object sender, RoutedEventArgs e)
    {
        try
        {
            if (Directory.Exists(_downloadDir))
                Process.Start(SafeChildWorkingDirectory.Apply(new ProcessStartInfo(_downloadDir) { UseShellExecute = true }, _downloadDir));
            else StatusText.Text = "Folder does not exist yet.";
        }
        catch (Exception ex) { StatusText.Text = "Open folder failed: " + ex.Message; }
    }

    private void OnRefresh(object sender, RoutedEventArgs e) { _vm.Refresh(); StatusText.Text = _vm.Status; }
    private void OnClose(object sender, RoutedEventArgs e) => Close();
}
