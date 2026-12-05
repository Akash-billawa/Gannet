using System.Windows;

namespace Gannet.Shell;

/// <summary>
/// Read-only modal preview for safe inline formats (plain text, raster images,
/// PDF metadata, and audio/video metadata). Never hosts HTML or web content.
/// </summary>
public partial class InlinePreviewDialog : Window
{
    public InlinePreviewDialog(string fileName, InlinePreviewResult result)
    {
        InitializeComponent();
        Title = string.IsNullOrWhiteSpace(fileName) ? "Preview" : fileName;
        CloseButton.Click += (_, _) => Close();

        if (result.Kind == InlinePreviewKind.Image && result.Image is not null)
        {
            DetailText.Visibility = Visibility.Collapsed;
            PreviewImage.Source = result.Image;
            PreviewImage.Visibility = Visibility.Visible;
            if (!string.IsNullOrWhiteSpace(result.Text))
            {
                ImageNoteText.Text = result.Text;
                ImageNoteText.Visibility = Visibility.Visible;
            }
        }
        else
        {
            PreviewImage.Visibility = Visibility.Collapsed;
            ImageNoteText.Visibility = Visibility.Collapsed;
            DetailText.Text = result.Text ?? result.Error ?? string.Empty;
            DetailText.Visibility = Visibility.Visible;
        }
    }
}
