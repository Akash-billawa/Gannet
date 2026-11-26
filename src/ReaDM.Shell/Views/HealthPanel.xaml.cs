using System;
using System.Windows;
using ReaDM.Shell.ViewModels;

namespace ReaDM.Shell.Views;

public partial class HealthPanel : Window
{
    private readonly HealthPanelViewModel _vm;
    private readonly HealthHost? _host;

    public HealthPanel(HealthPanelViewModel? vm = null, HealthHost? host = null)
    {
        InitializeComponent();
        _vm = vm ?? new HealthPanelViewModel();
        _host = host;
        DataContext = _vm;
        Refresh();
    }

    private void OnToggleMaster(object sender, RoutedEventArgs e)
    {
        if (_host is null) return;
        var enabling = !_host.Config.MasterEnabled;
        _host.SetMasterEnabled(enabling);
        MasterToggleButton.Content = enabling ? "Disable health display" : "Enable health display";
        if (!enabling) { BadgeText.Text = "—"; ConfidenceText.Text = "Confidence: None"; AgeText.Text = "no score"; }
    }

    public void Refresh()
    {
        BadgeText.Text = _vm.Badge;
        ConfidenceText.Text = "Confidence: " + _vm.Confidence;
        AgeText.Text = _vm.Age;
        PieceText.Text = _vm.PieceAvailability;
        FactorGrid.ItemsSource = _vm.Factors;
        HonestLimitsText.Text = _vm.HonestLimits;
    }

    // On-demand only (inspector-initiated). Never folded into the background badge.
    private void OnRefreshPiece(object sender, RoutedEventArgs e)
        => PieceText.Text = "On-demand bitfield read is inspector-only (not polled, not in badge).";
}
