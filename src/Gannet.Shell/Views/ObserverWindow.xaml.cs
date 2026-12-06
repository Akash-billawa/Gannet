using System;
using System.IO;
using System.Windows;
using Gannet.Core.Engine;
using Gannet.Core.Journal;
using Gannet.Shell.ViewModels;

namespace Gannet.Shell.Views;

// TASK 0.72 Phase E: read-only host for the Live + Timeline views. Reads the
// journal under the disposable/test profile root (or production root in normal
// runs). No control mutates the engine.
public partial class ObserverWindow : Window
{
    private readonly ObserverPanelViewModel _live = new();
    private readonly TimelineViewModel _timeline = new();
    private readonly string _journalPath;

    public ObserverWindow()
    {
        InitializeComponent();
        var root = ProfileRoot.Root;
        _journalPath = Path.Combine(root, "journal", "observer-journal.db");
        LiveGrid.ItemsSource = _live.Rows;
        TimelineGrid.ItemsSource = _timeline.Rows;
        Refresh();
    }

    private void Refresh()
    {
        try
        {
            if (!File.Exists(_journalPath))
            {
                StatusText.Text = "No journal yet — events appear after the observer runs.";
                return;
            }
            using var j = new TorrentJournal(_journalPath);
            var events = j.Query(limit: 2000);
            _live.Refresh(events);
            _timeline.Refresh(events);
            StatusText.Text = $"{events.Count} event(s) — {DateTime.Now:HH:mm:ss}";
        }
        catch (Exception ex)
        {
            StatusText.Text = "Journal read failed: " + ex.Message;
        }
    }

    private void OnRefresh(object sender, RoutedEventArgs e) => Refresh();
    private void OnClose(object sender, RoutedEventArgs e) => Close();
}
