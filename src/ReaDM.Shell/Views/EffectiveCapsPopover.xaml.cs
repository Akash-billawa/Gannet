using System.Collections.Generic;
using System.Windows;
using ReaDM.Core.Caps;
using ReaDM.Shell.ViewModels;

namespace ReaDM.Shell.Views;

public partial class EffectiveCapsPopover : Window
{
    private readonly EffectiveCapsPopoverViewModel _vm = new();

    public EffectiveCapsPopover(EffectiveCaps caps, IReadOnlyList<CapContributor>? contributors = null)
    {
        InitializeComponent();
        _vm.Load(caps, contributors);
        UploadEffectiveText.Text = _vm.UploadEffective;
        DownloadEffectiveText.Text = _vm.DownloadEffective;
        ConcurrentEffectiveText.Text = _vm.ConcurrentEffective;
        ContributorsGrid.ItemsSource = _vm.Upload;
        ForwardNoteText.Text = _vm.ForwardNote;
    }
}
