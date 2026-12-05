using System;
using System.Windows;
using System.Windows.Controls;
using Gannet.Core.ToolbarResponsive;

namespace Gannet.Shell.Views;

// TASK 0.95 (F17 / PANEL-TOOLBAR): user-initiated responsive-toolbar affordance.
// No action on load — the constructor only sets display state. Size-based
// density is ALREADY SHIPPED; this panel adds ONLY a user density request that
// is published on the shipped static edge (MainWindow reuses the existing
// OnToggleCompactDensity state path), a master toggle, the honest-limits text,
// and a read-only entry into the EXISTING customize-toolbar flow (AT-13).
public partial class ToolbarResponsivePanel : Window
{
    private const string DensitySource = "toolbar-responsive-panel";
    private readonly ToolbarResponsiveHost? _host;
    private readonly Action? _openCustomize;
    private bool _ready;

    public ToolbarResponsivePanel(ToolbarResponsiveHost? host, bool currentCompact, Action? openCustomize)
    {
        InitializeComponent();
        _host = host;
        _openCustomize = openCustomize;

        ToolbarMasterToggle.IsChecked = _host?.Config.MasterEnabled ?? true;
        ToolbarDensityToggle.SelectedIndex = currentCompact ? 1 : 0;
        ToolbarHonestLimits.Text = ToolbarFacts.HonestLimitsDisclosure;
        ToolbarStatusDisplay.Text =
            "Size-based density is already shipped; DPI changes reuse that existing path. " +
            "Density changes are user-initiated only.";
        _ready = true;
    }

    private void OnMasterToggleChanged(object sender, RoutedEventArgs e)
    {
        if (!_ready || _host is null) return;
        var enabled = ToolbarMasterToggle.IsChecked == true;
        _host.ApplyConfigNow(_host.Config with { MasterEnabled = enabled });
        ToolbarStatusDisplay.Text = enabled
            ? "Responsive toolbar features enabled."
            : "Responsive features inert — existing toolbar behavior applies.";
    }

    private void OnDensitySelectionChanged(object sender, SelectionChangedEventArgs e)
    {
        if (!_ready || _host is null) return;
        var density = ToolbarDensityToggle.SelectedIndex == 1
            ? ToolbarDensityPreference.Compact
            : ToolbarDensityPreference.Normal;

        // Records + journals the user-initiated intent. Returns null when master
        // off / invalid config / non-user source — never an automatic mutation.
        var request = _host.RequestDensity(density, DensitySource);
        if (request is null)
        {
            ToolbarStatusDisplay.Text =
                "Density change unavailable — master off, invalid config, or non-user source.";
            return;
        }

        ToolbarStatusDisplay.Text = $"Requested {density} density through the existing toolbar path.";
        // Publish on the static UI edge; MainWindow drives the EXISTING
        // OnToggleCompactDensity state path — no second toggle implementation.
        ToolbarResponsiveHost.DensityChangeRequested?.Invoke(request);
    }

    private void OnCustomizeEntry(object sender, RoutedEventArgs e)
    {
        // Read-only affordance: invokes the EXISTING customize-toolbar flow
        // supplied by MainWindow. No rebind, no AutomationId change (AT-13).
        if (_openCustomize is null)
        {
            ToolbarStatusDisplay.Text = "Customize toolbar is unavailable (host not wired).";
            return;
        }
        _openCustomize();
    }

    private void OnCaptionClose(object sender, RoutedEventArgs e) => Close();
}
