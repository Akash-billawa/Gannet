using System.Windows;
using Gannet.Core.Engine;

namespace Gannet.Shell;

/// <summary>
/// "Add trackers" for a torrent row (D-011 / AT-06 "where permitted").
/// The submitted list is validated as http/https/udp announce URLs with
/// no commas, spaces or control characters (aria2 splits on commas).
/// The dialog never touches the working copy of any other surface; it
/// returns the parsed list on OK and null on Cancel (empty list = OK
/// with no additions is rejected as a no-op).
/// </summary>
public partial class AddTrackersDialog : Window
{
    private static readonly string[] AllowedSchemes = { "http", "https", "udp" };

    /// <summary>Accepted http/https/udp announce URLs, trimmed; null on Cancel.</summary>
    public List<string>? Trackers { get; private set; }

    public AddTrackersDialog()
    {
        InitializeComponent();
    }

    private void OnLoaded(object sender, RoutedEventArgs e) => TrackersBox.Focus();

    // TASK 0.54 (Feature F13 / B7): the owner pre-computes the effective
    // tiers (live tellStatus when the row has a GID, else the descriptor +
    // settings computation). Read-only surface; never parses anything here.
    public void SetEffectiveTiers(string formattedTiers)
    {
        if (string.IsNullOrWhiteSpace(formattedTiers)) return;
        TorrentEffectiveTiersList.Text = formattedTiers;
        TorrentEffectiveTiersList.Visibility = Visibility.Visible;
        TorrentEffectiveTiersCaption.Visibility = Visibility.Visible;
    }

    private void OnAdd(object sender, RoutedEventArgs e)
    {
        var input = TrackersBox.Text ?? "";
        var lines = input.Split(new[] { "\r\n", "\n", "\r" }, StringSplitOptions.None);
        var found = new List<string>();
        foreach (var raw in lines)
        {
            var line = raw.Trim();
            if (line.Length == 0) continue;
            if (line.Contains(',') || line.Contains(' ') || line.Any(char.IsControl))
            {
                Reject("Invalid tracker URL (commas, spaces or control characters are not allowed): " + Truncate(line));
                return;
            }
            if (!Uri.TryCreate(line, UriKind.Absolute, out var uri))
            {
                Reject("Not an absolute URL: " + Truncate(line));
                return;
            }
            if (!AllowedSchemes.Contains(uri.Scheme, StringComparer.OrdinalIgnoreCase))
            {
                Reject("Only http, https and udp announce URLs are supported: " + Truncate(line));
                return;
            }
            found.Add(line);
        }

        if (found.Count == 0)
        {
            Reject("No tracker URLs were entered.");
            return;
        }

        Trackers = found;
        DialogResult = true;
    }

    private void Reject(string message)
    {
        ErrorLine.Text = message;
        ErrorLine.Visibility = Visibility.Visible;
        TrackersBox.Focus(); // return focus to the invalid field (keyboard path)
    }

    private static string Truncate(string value) => value.Length <= 96 ? value : value[..93] + "...";
}
