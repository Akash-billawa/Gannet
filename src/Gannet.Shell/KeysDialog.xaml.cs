using System;
using System.Linq;
using System.Windows;
using System.Windows.Controls;
using Gannet.Core.Engine;

namespace Gannet.Shell;

/// <summary>
/// Small modal editor for the two browser-link click modifiers. The caller
/// passes the two persisted values; the dialog returns canonical choices and
/// never accepts the same non-None modifier for both rows.
/// </summary>
public partial class KeysDialog : Window
{
    public string ForceKey { get; private set; } = SpecialKeyPolicy.DefaultForce;
    public string PreventKey { get; private set; } = SpecialKeyPolicy.DefaultPrevent;

    public KeysDialog(string? forceKey = null, string? preventKey = null)
    {
        InitializeComponent();
        Populate(ForceCombo);
        Populate(PreventCombo);
        SelectKey(ForceCombo, forceKey ?? SpecialKeyPolicy.DefaultForce);
        SelectKey(PreventCombo, preventKey ?? SpecialKeyPolicy.DefaultPrevent);
    }

    private static void Populate(ComboBox box)
    {
        box.Items.Add(new ComboBoxItem { Content = Strings.Get("key-none"), Tag = SpecialKeyPolicy.NoneKey });
        box.Items.Add(new ComboBoxItem { Content = Strings.Get("key-ctrl"), Tag = SpecialKeyPolicy.CtrlKey });
        box.Items.Add(new ComboBoxItem { Content = Strings.Get("key-shift"), Tag = SpecialKeyPolicy.ShiftKey });
        box.Items.Add(new ComboBoxItem { Content = Strings.Get("key-alt"), Tag = SpecialKeyPolicy.AltKey });
    }

    private static void SelectKey(ComboBox box, string raw)
    {
        var wanted = SpecialKeyPolicy.Normalize(raw);
        foreach (var item in box.Items.OfType<ComboBoxItem>())
        {
            if (string.Equals((string?)item.Tag, wanted, StringComparison.Ordinal))
            {
                box.SelectedItem = item;
                return;
            }
        }

        box.SelectedIndex = 0;
    }

    private static string ReadSelection(ComboBox box) =>
        box.SelectedItem is ComboBoxItem { Tag: string tag } ? tag : SpecialKeyPolicy.NoneKey;

    private void OnSelectionChanged(object sender, SelectionChangedEventArgs e) =>
        ConflictText.Visibility = Visibility.Collapsed;

    private void OnOk(object sender, RoutedEventArgs e)
    {
        var force = ReadSelection(ForceCombo);
        var prevent = ReadSelection(PreventCombo);
        if (!SpecialKeyPolicy.IsValidConfiguration(force, prevent))
        {
            ConflictText.Text = Strings.Get("keys-conflict");
            ConflictText.Visibility = Visibility.Visible;
            return;
        }

        ForceKey = force;
        PreventKey = prevent;
        DialogResult = true;
    }
}
