using System;
using System.Linq;
using System.Windows;
using Gannet.Core.Doctor;
using Gannet.Shell.ViewModels;

namespace Gannet.Shell.Views;

// TASK 0.76 (D5): Doctor card host. No auto-fix control by design.
public partial class DoctorCardWindow : Window
{
    private readonly DoctorCardViewModel _vm;
    private readonly DoctorContext _context;

    public DoctorCardWindow(DoctorService service)
    {
        InitializeComponent();
        _vm = new DoctorCardViewModel(service);
        Grid.ItemsSource = _vm.Diagnoses;
        _context = new DoctorContext
        {
            Torrent = new DoctorTorrent("t", "Stalled", 0, false, 0, "lan", false, false, 0, 0, false, null, null, "tracker.example")
        };
        Evaluate();
    }

    private void Evaluate()
    {
        _vm.Evaluate("t", _context);
        VerdictText.Text = _vm.Verdict;
        StatusText.Text = _vm.Status;
    }

    private void OnRunTest(object sender, RoutedEventArgs e)
    {
        var selected = Grid.SelectedItem as DoctorDiagnosisViewModel
            ?? _vm.Diagnoses.FirstOrDefault();
        if (selected is null || !selected.CanRunTest)
        {
            StatusText.Text = "No safe read-only test for this diagnosis.";
            return;
        }
        StatusText.Text = _vm.RunTest(selected.OneTest, _context);
    }

    private void OnRefresh(object sender, RoutedEventArgs e) => Evaluate();
    private void OnClose(object sender, RoutedEventArgs e) => Close();
}
