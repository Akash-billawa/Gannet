using System.Diagnostics;
using System.IO;
using System.Windows;
using System.Windows.Documents;
using System.Windows.Media;
using System.Text.RegularExpressions;
using Gannet.Core.Processes;

namespace Gannet.Shell;

// Read-only view of the bundled CHANGELOG.md. The file ships next to the
// executable (see Gannet.Shell.csproj content include), so release history is
// readable offline and without contacting anything. A missing or empty file
// is stated explicitly instead of showing an empty box.
public partial class ChangelogDigest : Window
{
    // The changelog ships as text; the cap only guards a pathological
    // (corrupt-install) file from being slurped into the UI unbounded.
    private const long MaxChangelogBytes = 1 << 20; // 1 MiB

    public ChangelogDigest() : this(null) { }

    internal ChangelogDigest(string? focusVersion)
    {
        InitializeComponent();
        var (text, available) = ReadBundled();
        if (available)
        {
            var toRender = focusVersion is not null
                ? ExtractVersionSection(text, focusVersion) ?? text
                : text;
            NotesBox.Document = MarkdownRender(toRender);
        }
        else
        {
            var doc = new FlowDocument
            {
                FontFamily = (FontFamily)FindResource("UiFontFamily"),
                FontSize = 12
            };
            doc.Blocks.Add(new Paragraph(new Run("The changelog is not available in this installation."))
            {
                Foreground = (Brush)FindResource("TextSecondaryBrush")
            });
            NotesBox.Document = doc;
        }
    }

    internal static (string Text, bool Available) ReadBundled()
    {
        try
        {
            var path = Path.Combine(AppContext.BaseDirectory, "CHANGELOG.md");
            if (!File.Exists(path)) return (string.Empty, false);
            var length = new FileInfo(path).Length;
            if (length == 0 || length > MaxChangelogBytes) return (string.Empty, false);
            return (File.ReadAllText(path), true);
        }
        catch
        {
            // A missing changelog is a graceful empty state, never a crash.
            return (string.Empty, false);
        }
    }

    internal static string? ExtractVersionSection(string markdown, string version)
    {
        if (string.IsNullOrEmpty(markdown) || string.IsNullOrWhiteSpace(version))
        {
            return null;
        }

        var target = version.Trim();
        var lines = markdown.Replace("\r\n", "\n").Split('\n');
        var startIndex = -1;

        for (var i = 0; i < lines.Length; i++)
        {
            if (IsMatchingVersionHeading(lines[i], target))
            {
                startIndex = i;
                break;
            }
        }

        if (startIndex < 0)
        {
            return null;
        }

        var endIndex = lines.Length;
        for (var i = startIndex + 1; i < lines.Length; i++)
        {
            if (lines[i].StartsWith("## ", StringComparison.Ordinal))
            {
                endIndex = i;
                break;
            }
        }

        return string.Join("\n", lines[startIndex..endIndex]).Trim();
    }

    private static bool IsMatchingVersionHeading(string line, string targetVersion)
    {
        if (!line.StartsWith("## ", StringComparison.Ordinal))
        {
            return false;
        }

        var headingBody = line[3..].Trim();
        if (headingBody.Length == 0)
        {
            return false;
        }

        string headingVersion;
        if (headingBody.StartsWith('['))
        {
            var closeIdx = headingBody.IndexOf(']');
            if (closeIdx <= 1)
            {
                return false;
            }
            headingVersion = headingBody[1..closeIdx].Trim();
        }
        else
        {
            var endIdx = 0;
            while (endIdx < headingBody.Length && !char.IsWhiteSpace(headingBody[endIdx]))
            {
                endIdx++;
            }
            headingVersion = headingBody[..endIdx];
        }

        return string.Equals(headingVersion, targetVersion, StringComparison.OrdinalIgnoreCase);
    }

    // Minimal, dependency-free Markdown -> FlowDocument renderer for the
    // bundled changelog. Supports headings (#/##/###), bullet lists, bold,
    // italics and [text](url) links. Unknown constructs render as plain text;
    // nothing is mangled, nothing is hidden.
    private FlowDocument MarkdownRender(string markdown)
    {
        var doc = new FlowDocument
        {
            PagePadding = new Thickness(0),
            FontFamily = (FontFamily)FindResource("UiFontFamily"),
            FontSize = 12,
            Foreground = (Brush)FindResource("TextPrimaryBrush")
        };

        var lines = markdown.Replace("\r\n", "\n").Split('\n');
        System.Windows.Documents.List? list = null;

        foreach (var rawLine in lines)
        {
            var line = rawLine.TrimEnd();

            // Blank line: end the current list block
            if (string.IsNullOrWhiteSpace(line))
            {
                list = null;
                continue;
            }

            // Headings
            if (line.StartsWith("### ", StringComparison.Ordinal))
            {
                AddHeading(doc, line[4..], 12.5, true);
                continue;
            }
            if (line.StartsWith("## ", StringComparison.Ordinal))
            {
                AddHeading(doc, line[3..], 15.5, true);
                continue;
            }
            if (line.StartsWith("# ", StringComparison.Ordinal))
            {
                AddHeading(doc, line[2..], 18, true);
                continue;
            }

            // Bullet list item
            if (line.StartsWith("- ", StringComparison.Ordinal)
                || line.StartsWith("* ", StringComparison.Ordinal))
            {
                if (list is null)
                {
                    list = new System.Windows.Documents.List
                    {
                        MarkerStyle = System.Windows.TextMarkerStyle.Disc,
                        Margin = new Thickness(16, 4, 0, 4),
                        Padding = new Thickness(0)
                    };
                    doc.Blocks.Add(list);
                }
                var item = new ListItem(new Paragraph(InlineSpans(line[2..].TrimStart()))
                {
                    Margin = new Thickness(0, 1, 0, 1)
                });
                list.ListItems.Add(item);
                continue;
            }

            // Any non-bullet line ends the list block
            list = null;

            // Plain paragraph
            var para = new Paragraph(InlineSpans(line));
            para.Margin = new Thickness(0, 3, 0, 3);
            doc.Blocks.Add(para);
        }

        if (doc.Blocks.Count == 0)
        {
            doc.Blocks.Add(new Paragraph(new Run("(empty changelog)")));
        }

        return doc;
    }

    private void AddHeading(FlowDocument doc, string text, double fontSize, bool bold)
    {
        var p = new Paragraph(new Run(text))
        {
            FontSize = fontSize,
            FontWeight = bold ? FontWeights.SemiBold : FontWeights.Normal,
            Margin = new Thickness(0, 10, 0, 4)
        };
        doc.Blocks.Add(p);
    }

    // Parse **bold**, *italic*, and [text](url) into a single Span of inlines.
    private static Span InlineSpans(string text)
    {
        // Tokenize: link first (contains no stray *), then bold, then italic.
        var span = new Span();
        var remaining = text;
        while (remaining.Length > 0)
        {
            var linkMatch = Regex.Match(remaining, @"\[(?<text>[^\]]+)\]\((?<url>[^)]+)\)");
            var boldMatch = Regex.Match(remaining, @"\*\*(?<text>.*?)\*\*");
            var italicMatch = Regex.Match(remaining, @"\*(?<text>[^*]+)\*");

            int linkIdx = linkMatch.Success ? linkMatch.Index : int.MaxValue;
            int boldIdx = boldMatch.Success ? boldMatch.Index : int.MaxValue;
            int italicIdx = italicMatch.Success ? italicMatch.Index : int.MaxValue;

            int nextIdx = Math.Min(linkIdx, Math.Min(boldIdx, italicIdx));
            if (nextIdx == int.MaxValue)
            {
                span.Inlines.Add(new Run(remaining));
                break;
            }
            if (nextIdx > 0) span.Inlines.Add(new Run(remaining[..nextIdx]));

            if (nextIdx == linkIdx)
            {
                var link = new Hyperlink(new Run(linkMatch.Groups["text"].Value));
                link.NavigateUri = new Uri(linkMatch.Groups["url"].Value, UriKind.Absolute);
                link.Click += (_, _) =>
                {
                    try { Process.Start(SafeChildWorkingDirectory.Apply(new ProcessStartInfo(link.NavigateUri.ToString()) { UseShellExecute = true })); } catch { }
                };
                span.Inlines.Add(link);
                remaining = remaining[(linkMatch.Index + linkMatch.Length)..];
            }
            else if (nextIdx == boldIdx)
            {
                span.Inlines.Add(new Bold(new Run(boldMatch.Groups["text"].Value)));
                remaining = remaining[(boldMatch.Index + boldMatch.Length)..];
            }
            else // italic
            {
                span.Inlines.Add(new Italic(new Run(italicMatch.Groups["text"].Value)));
                remaining = remaining[(italicMatch.Index + italicMatch.Length)..];
            }
        }
        return span;
    }

    private void OnClose(object sender, RoutedEventArgs e) => Close();

    // Plain-text view of the rendered markdown (used by diagnostics and smokes).
    internal string PlainText => new TextRange(NotesBox.Document.ContentStart, NotesBox.Document.ContentEnd).Text;
}
