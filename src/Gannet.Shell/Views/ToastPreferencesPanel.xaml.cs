using System;
using System.Windows;
using System.Windows.Controls;
using Gannet.Core.ToastPreferences;

namespace Gannet.Shell.Views;

// TASK 0.97 (F27 / PANEL-TOAST): user-initiated, ADDITIVE in-app toast preference
// affordance. No action on load beyond displaying the persisted state: the
// constructor never calls RequestToggle / ProcessEvent / ShowToast. Per-event
// toggles publish a user request through the SHIPPED host (source "toast-panel"),
// which gates the existing in-app ShowToast at its call sites. No new rendering
// path, no native OS toast, no second polling loop, no existing AutomationId
// rebind (AT-13 — all ids on this dialog are new).
public partial class ToastPreferencesPanel : Window
{
    private const string DisplaySource = "toast-panel";
    private readonly ToastPreferencesHost? _host;
    private bool _ready;
    private bool _suppressToggle;

    public ToastPreferencesPanel(ToastPreferencesHost? host)
    {
        InitializeComponent();
        _host = host;
        var config = host?.Config ?? ToastNotificationConfig.Default;
        ToastMasterToggle.IsChecked = config.MasterEnabled;
        ToastCompletionToggle.IsChecked = config.ShowCompletionToast;
        ToastErrorToggle.IsChecked = config.ShowErrorToast;
        ToastWarningToggle.IsChecked = config.ShowWarningToast;
        // §2.5 honest-limits disclosure VERBATIM from the frozen Core fact.
        ToastHonestLimits.Text = ToastFacts.HonestLimitsDisclosure;
        ToastExistingUINote.Text =
            "Completion, error and duplicate-link notifications are still rendered by the existing in-app " +
            "ShowToast surface (the same window TextBlocks as before). This panel only decides whether " +
            "that existing call is made; it does not create a new toast control, a Windows Action Center " +
            "entry, or a second notification framework. Existing AutomationIds are unchanged (AT-13).";
        _ready = true;
    }

    private void OnMasterToggleChanged(object sender, RoutedEventArgs e)
    {
        if (!_ready || _host is null) return;
        var enabled = ToastMasterToggle.IsChecked == true;
        _host.ApplyConfigNow(_host.Config with { MasterEnabled = enabled });
        ToastStatusDisplay.Text = enabled
            ? "Toast preference features enabled; per-event toggles are active."
            : "Toast features inert — existing in-app notifications continue unchanged.";
    }

    private void OnEventToggleChanged(object sender, RoutedEventArgs e)
    {
        if (!_ready || _host is null || _suppressToggle) return;
        var (type, label) = sender switch
        {
            _ when ReferenceEquals(sender, ToastCompletionToggle) => (ToastEventType.Completion, "completion"),
            _ when ReferenceEquals(sender, ToastErrorToggle) => (ToastEventType.Error, "error"),
            _ when ReferenceEquals(sender, ToastWarningToggle) => (ToastEventType.Warning, "warning"),
            _ => (ToastEventType.Completion, "completion")
        };
        var visible = ((CheckBox)sender).IsChecked == true;
        var request = _host.RequestToggle(type, visible, DisplaySource);
        if (request is null)
        {
            ToastStatusDisplay.Text = "Preference change unavailable — master off, invalid config, or non-user source.";
            _suppressToggle = true;
            ((CheckBox)sender).IsChecked = !visible;
            _suppressToggle = false;
            return;
        }
        ToastStatusDisplay.Text = $"{label} toast visibility {(visible ? "enabled" : "disabled")} — " +
            "request published on the shipped host edge and persisted.";
    }

    // Called by MainWindow through the shipped static edge. Only updates this
    // panel's own status text — no second toggle implementation and no existing
    // UI state is changed.
    public void OnTogglePublished(ToastPreferenceRequest request)
    {
        if (!_ready || request is null) return;
        if (!Dispatcher.CheckAccess())
        {
            Dispatcher.BeginInvoke(new Action(() => OnTogglePublished(request)));
            return;
        }
        ToastStatusDisplay.Text = $"{request.EventType} toast visibility set to " +
            $"{(request.Visible ? "on" : "off")} by '{request.Source}' (id {request.RequestId}).";
    }

    private void OnCaptionClose(object sender, RoutedEventArgs e) => Close();
}
