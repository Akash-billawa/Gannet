using System.IO;
using System.Windows;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using Gannet.Core.QrTransfer;

namespace Gannet.Shell;

/// <summary>
/// Foreground and background colors used when rendering Gannet QR codes.
/// </summary>
/// <remarks>
/// QR codes always render as dark modules on a white background regardless of Gannet's UI theme,
/// because camera scanners such as Android ML Kit do not decode inverted light-on-dark QR codes.
/// </remarks>
internal static class QrThemeColors
{
    private static readonly Color LightDarkModule = Color.FromRgb(0x11, 0x13, 0x18);

    /// <summary>
    /// Returns the standard dark-on-white QR module and quiet-zone colors regardless of <paramref name="darkTheme"/>.
    /// QR codes must remain dark modules on a white background for camera scanners (ML Kit rejects inverted codes).
    /// </summary>
    public static (Color Dark, Color Light) For(bool darkTheme)
    {
        _ = darkTheme;
        return (LightDarkModule, Colors.White);
    }
}

/// <summary>
/// Renders <see cref="QrMatrix"/> symbols to frozen bitmaps, saves PNGs, and decodes clean axis-aligned
/// Gannet-generated QR images.
/// </summary>
/// <remarks>
/// <see cref="TryDecode"/> supports clean, axis-aligned Gannet-generated PNG/JPEG QR images only.
/// Camera photos, rotated/skewed symbols, perspective distortion, and arbitrary image framing are not supported.
/// </remarks>
internal static class QrCodeImage
{
    private const int ModuleScale = 6;
    private const int MaxImageDimension = 2048;

    public static BitmapSource Render(QrMatrix matrix, bool darkTheme)
    {
        ArgumentNullException.ThrowIfNull(matrix);
        if (matrix.Modules is null)
        {
            throw new ArgumentException("QR matrix modules cannot be null.", nameof(matrix));
        }

        int rows = matrix.Modules.GetLength(0);
        int cols = matrix.Modules.GetLength(1);
        if (rows <= 0 || rows != cols)
        {
            throw new ArgumentException("QR matrix must be non-empty and square.", nameof(matrix));
        }

        int pixelSize = rows * ModuleScale;
        int stride = pixelSize * 4;
        byte[] pixels = new byte[stride * pixelSize];

        (Color darkColor, Color lightColor) = QrThemeColors.For(darkTheme);
        FillRect(pixels, stride, 0, 0, pixelSize, pixelSize, lightColor);

        for (int r = 0; r < rows; r++)
        {
            for (int c = 0; c < cols; c++)
            {
                if (matrix.Modules[r, c])
                {
                    FillRect(pixels, stride, c * ModuleScale, r * ModuleScale, ModuleScale, ModuleScale, darkColor);
                }
            }
        }

        var bitmap = new WriteableBitmap(pixelSize, pixelSize, 96, 96, PixelFormats.Bgra32, null);
        bitmap.WritePixels(new Int32Rect(0, 0, pixelSize, pixelSize), pixels, stride, 0);
        bitmap.Freeze();
        return bitmap;
    }

    /// <summary>
    /// Decodes a clean, axis-aligned Gannet-generated QR image (PNG or JPEG) into its embedded text payload.
    /// </summary>
    /// <remarks>
    /// This decodes clean, axis-aligned Gannet-generated QR images only.
    /// Images larger than 2048x2048 pixels, non-square images, and noisy or skewed camera photos are rejected.
    /// </remarks>
    public static bool TryDecode(string imagePath, out string text, out string error)
    {
        text = "";

        if (string.IsNullOrWhiteSpace(imagePath) || !Path.IsPathRooted(imagePath))
        {
            error = "Please choose a valid image file.";
            return false;
        }

        if (!File.Exists(imagePath))
        {
            error = "The selected image file could not be found.";
            return false;
        }

        try
        {
            using var stream = File.OpenRead(imagePath);
            var bitmap = new BitmapImage();
            bitmap.BeginInit();
            bitmap.CacheOption = BitmapCacheOption.OnLoad;
            bitmap.CreateOptions = BitmapCreateOptions.IgnoreColorProfile;
            bitmap.StreamSource = stream;
            bitmap.EndInit();
            bitmap.Freeze();

            int width = bitmap.PixelWidth;
            int height = bitmap.PixelHeight;
            if (width <= 0 || height <= 0)
            {
                error = "The image is empty or unreadable.";
                return false;
            }

            if (width > MaxImageDimension || height > MaxImageDimension)
            {
                error = "Image dimensions exceed the 2048x2048 limit.";
                return false;
            }

            if (width != height)
            {
                error = "Image must be a square Gannet QR code.";
                return false;
            }

            var converted = new FormatConvertedBitmap(bitmap, PixelFormats.Bgra32, null, 0);
            var writable = new WriteableBitmap(converted);

            int stride = width * 4;
            byte[] pixels = new byte[stride * height];
            writable.CopyPixels(pixels, stride, 0);

            if (width % ModuleScale == 0 && IsValidOuterModuleCount(width / ModuleScale))
            {
                if (TryDecodeAtScale(pixels, stride, width, ModuleScale, out text))
                {
                    error = "";
                    return true;
                }
            }

            int minModules = 21 + QrCodeMatrix.QuietZoneModules * 2;
            int maxModules = 21 + 4 * (QrCodeMatrix.MaxVersion - 1) + QrCodeMatrix.QuietZoneModules * 2;
            for (int modules = minModules; modules <= maxModules; modules += 4)
            {
                if (width % modules != 0)
                {
                    continue;
                }

                int scale = width / modules;
                if (scale == ModuleScale || scale < 1)
                {
                    continue;
                }

                if (TryDecodeAtScale(pixels, stride, width, scale, out text))
                {
                    error = "";
                    return true;
                }
            }

            error = "Image does not contain a valid Gannet QR code.";
            return false;
        }
        catch
        {
            text = "";
            error = "Could not decode the selected image file.";
            return false;
        }
    }

    public static void SavePng(BitmapSource source, string path)
    {
        ArgumentNullException.ThrowIfNull(source);
        if (string.IsNullOrWhiteSpace(path) || !Path.IsPathRooted(path))
        {
            throw new ArgumentException("Save path must be a non-empty absolute path.", nameof(path));
        }

        var encoder = new PngBitmapEncoder();
        encoder.Frames.Add(BitmapFrame.Create(source));
        using var stream = File.Create(path);
        encoder.Save(stream);
    }

    private static bool TryDecodeAtScale(byte[] pixels, int stride, int pixelSize, int scale, out string text)
    {
        int moduleCount = pixelSize / scale;
        var matrix = new bool[moduleCount, moduleCount];
        int half = scale / 2;

        for (int r = 0; r < moduleCount; r++)
        {
            int py = r * scale + half;
            for (int c = 0; c < moduleCount; c++)
            {
                int px = c * scale + half;
                matrix[r, c] = IsDarkPixel(pixels, stride, px, py);
            }
        }

        QrDecodeResult result = QrCodeMatrix.Decode(matrix);
        if (result.Success && result.Text is not null)
        {
            text = result.Text;
            return true;
        }

        // Support dark-theme Gannet QR images (light modules on dark quiet-zone background).
        if (matrix[0, 0])
        {
            var inverted = new bool[moduleCount, moduleCount];
            for (int r = 0; r < moduleCount; r++)
            {
                for (int c = 0; c < moduleCount; c++)
                {
                    inverted[r, c] = !matrix[r, c];
                }
            }

            QrDecodeResult invertedResult = QrCodeMatrix.Decode(inverted);
            if (invertedResult.Success && invertedResult.Text is not null)
            {
                text = invertedResult.Text;
                return true;
            }
        }

        text = "";
        return false;
    }

    private static bool IsValidOuterModuleCount(int count)
    {
        int minOuter = 21 + QrCodeMatrix.QuietZoneModules * 2;
        int maxOuter = 21 + 4 * (QrCodeMatrix.MaxVersion - 1) + QrCodeMatrix.QuietZoneModules * 2;
        return count >= minOuter && count <= maxOuter && (count - minOuter) % 4 == 0;
    }

    private static bool IsDarkPixel(byte[] pixels, int stride, int x, int y)
    {
        int offset = y * stride + x * 4;
        int b = pixels[offset];
        int g = pixels[offset + 1];
        int r = pixels[offset + 2];
        return (r + g + b) / 3 < 128;
    }

    private static void FillRect(byte[] pixels, int stride, int x, int y, int width, int height, Color color)
    {
        for (int py = y; py < y + height; py++)
        {
            int rowStart = py * stride;
            for (int px = x; px < x + width; px++)
            {
                int offset = rowStart + px * 4;
                pixels[offset] = color.B;
                pixels[offset + 1] = color.G;
                pixels[offset + 2] = color.R;
                pixels[offset + 3] = 255;
            }
        }
    }
}
