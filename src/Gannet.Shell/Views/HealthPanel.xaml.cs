using System;
using System.Windows;
using Gannet.Shell.ViewModels;

namespace Gannet.Shell.Views;

public partial class HealthPanel : Window
{
    private readonly HealthPanelViewModel _vm;
    private readonly HealthHost? _host;
    private readonly Func<string?>? _gidProvider;

    public HealthPanel(
        HealthPanelViewModel? vm = null,
        HealthHost? host = null,
        Func<string?>? gidProvider = null)
    {
        InitializeComponent();
        _vm = vm ?? new HealthPanelViewModel();
        _host = host;
        _gidProvider = gidProvider;
        DataContext = _vm;
        Refresh();
    }

    private void OnToggleMaster(object sender, RoutedEventArgs e)
    {
        if (_host is null) return;
        var enabling = !_host.Config.MasterEnabled;
        _host.SetMasterEnabled(enabling);
        MasterToggleButton.Content = enabling ? "Disable health display" : "Enable health display";
        if (!enabling)
        {
            _vm.Update(null);
            Refresh();
        }
    }

    public void Refresh()
    {
        BadgeText.Text = _vm.Badge;
        ConfidenceText.Text = HealthPanelText.ConfidenceLabel(_vm.Confidence);
        AgeText.Text = HealthPanelText.AgeLabel(_vm.Age);
        PieceText.Text = _vm.PieceAvailability;
        PieceDetailText.Text = _vm.PieceDetail;
        PieceDetailText.Visibility = string.IsNullOrWhiteSpace(_vm.PieceDetail)
            ? Visibility.Collapsed : Visibility.Visible;
        FactorGrid.ItemsSource = _vm.Factors;
        var hasFactors = _vm.HasFactors;
        FactorGrid.Visibility = hasFactors ? Visibility.Visible : Visibility.Collapsed;
        FactorsEmptyText.Text = _vm.FactorsEmptyMessage;
        FactorsEmptyText.Visibility = hasFactors ? Visibility.Collapsed : Visibility.Visible;
        HonestLimitsText.Text = _vm.HonestLimits;
    }

    // On-demand only (inspector-initiated). Never folded into the background badge.
    private async void OnRefreshPiece(object sender, RoutedEventArgs e)
    {
        if (_host is null)
        {
            _vm.UpdatePiece(null);
            Refresh();
            return;
        }

        var gid = _gidProvider?.Invoke();
        if (string.IsNullOrWhiteSpace(gid))
        {
            _vm.SetPieceStatus(
                "Select a torrent row first, then refresh.",
                "The on-demand read needs one torrent; nothing was polled in the background.");
            Refresh();
            return;
        }

        RefreshPieceButton.IsEnabled = false;
        try
        {
            _vm.SetPieceStatus(
                "Reading peer piece maps on demand…",
                "One aria2.getPeers read for the selected torrent; no background loop.");
            Refresh();
            _vm.UpdatePiece(await _host.ReadPieceAvailabilityAsync(gid));
        }
        catch
        {
            _vm.SetPieceStatus(
                "The on-demand peer piece read did not complete.",
                "No background retry was started; refresh again to retry.");
        }
        finally
        {
            RefreshPieceButton.IsEnabled = true;
            Refresh();
        }
    }

    private void OnCaptionClose(object sender, RoutedEventArgs e) => Close();
}
