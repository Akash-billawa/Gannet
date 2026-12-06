using System.IO;
using System.Net.Http;
using System.Text;
using System.Text.RegularExpressions;
using System.Windows.Media;
using System.Windows.Media.Imaging;

namespace Gannet.Shell;

public enum InlinePreviewKind { None, Text, Image, PdfMetadata, MediaMetadata }

public sealed record InlinePreviewResult(
    bool Available,
    string? Error,
    InlinePreviewKind Kind,
    string? Text,
    ImageSource? Image,
    long BytesRead);

/// <summary>
/// Safe, bounded inline preview fetcher and decoder for Download File Info.
/// Never executes files, invokes external players, renders HTML/SVG, or writes to disk.
/// </summary>
public static class InlinePreview
{
    public const int MaxBytes = 4 * 1024 * 1024;
    public const int TextPreviewBytes = 64 * 1024;
    public const int MaxTextChars = 4000;
    public static readonly TimeSpan FetchTimeout = TimeSpan.FromSeconds(10);

    private const int PdfHeaderInspectBytes = 8 * 1024;
    private const int MaxImageDimension = 1024;

    private static readonly HashSet<string> PdfExtensions = new(StringComparer.OrdinalIgnoreCase)
    {
        ".pdf"
    };

    private static readonly HashSet<string> TextExtensions = new(StringComparer.OrdinalIgnoreCase)
    {
        ".txt", ".md", ".log", ".rtf"
    };

    private static readonly HashSet<string> ImageExtensions = new(StringComparer.OrdinalIgnoreCase)
    {
        ".png", ".jpg", ".jpeg", ".bmp", ".webp", ".gif"
    };

    private static readonly HashSet<string> MediaExtensions = new(StringComparer.OrdinalIgnoreCase)
    {
        ".mp3", ".wav", ".flac", ".ogg", ".m4a", ".aac", ".opus",
        ".mp4", ".mkv", ".avi", ".mov", ".webm", ".m4v"
    };

    private static readonly Regex PdfVersionRegex = new(
        @"^%PDF-(\d+\.\d+)",
        RegexOptions.CultureInvariant,
        TimeSpan.FromMilliseconds(250));

    private static readonly Regex PdfPagesCountRegex = new(
        @"/Type\s*/Pages\b[^<>]{0,8192}?/Count\s+(\d{1,9})\b",
        RegexOptions.Singleline | RegexOptions.CultureInvariant,
        TimeSpan.FromMilliseconds(250));

    private static readonly Regex ExcessBlankLinesRegex = new(
        @"(\r?\n){5,}",
        RegexOptions.CultureInvariant,
        TimeSpan.FromMilliseconds(500));

    private static readonly UTF8Encoding Utf8Replacement = new(
        encoderShouldEmitUTF8Identifier: false,
        throwOnInvalidBytes: false);

    public static bool IsSupported(string? fileName)
    {
        if (string.IsNullOrWhiteSpace(fileName)) return false;
        var ext = Path.GetExtension(fileName.Trim());
        if (string.IsNullOrEmpty(ext)) return false;
        return PdfExtensions.Contains(ext)
            || TextExtensions.Contains(ext)
            || ImageExtensions.Contains(ext)
            || MediaExtensions.Contains(ext);
    }

    public static string SanitizeText(string? raw)
    {
        if (string.IsNullOrEmpty(raw)) return string.Empty;

        var sb = new StringBuilder(Math.Min(raw.Length, MaxTextChars * 2));
        foreach (var ch in raw)
        {
            if (ch is '\r' or '\n' or '\t')
            {
                sb.Append(ch);
            }
            else if (char.IsControl(ch))
            {
                sb.Append(' ');
            }
            else
            {
                sb.Append(ch);
            }
        }

        var collapsed = ExcessBlankLinesRegex.Replace(sb.ToString(), "\n\n\n\n");
        return collapsed.Length > MaxTextChars
            ? collapsed[..MaxTextChars]
            : collapsed;
    }

    public static async Task<InlinePreviewResult> FetchAsync(
        HttpClient http,
        string url,
        string fileName,
        long totalSize,
        CancellationToken ct = default)
    {
        if (string.IsNullOrWhiteSpace(url)
            || !Uri.TryCreate(url, UriKind.Absolute, out var uri)
            || (uri.Scheme != Uri.UriSchemeHttp && uri.Scheme != Uri.UriSchemeHttps))
        {
            return Fail("only http(s) previews are allowed");
        }

        if (totalSize <= 0)
            return Fail("file size is unknown or empty");

        if (totalSize > MaxBytes)
            return Fail($"file too large to preview ({totalSize:N0} bytes; limit {MaxBytes:N0})");

        if (!IsSupported(fileName))
            return Fail("file type is not supported for inline preview");

        var ext = Path.GetExtension(fileName.Trim()).ToLowerInvariant();
        if (MediaExtensions.Contains(ext))
        {
            return new InlinePreviewResult(
                Available: true,
                Error: null,
                Kind: InlinePreviewKind.MediaMetadata,
                Text: $"Audio/Video file, {totalSize} bytes. Media playback is not previewed.",
                Image: null,
                BytesRead: 0);
        }

        if (http is null)
            return Fail("HTTP client is unavailable");

        try
        {
            using var timeoutCts = CancellationTokenSource.CreateLinkedTokenSource(ct);
            timeoutCts.CancelAfter(FetchTimeout);

            using var response = await http.GetAsync(
                uri,
                HttpCompletionOption.ResponseHeadersRead,
                timeoutCts.Token).ConfigureAwait(false);

            if (!response.IsSuccessStatusCode)
                return Fail($"HTTP {(int)response.StatusCode} while fetching preview");

            if (response.Content.Headers.ContentLength is { } contentLength && contentLength > MaxBytes)
                return Fail($"file too large to preview ({contentLength:N0} bytes; limit {MaxBytes:N0})");

            await using var stream = await response.Content.ReadAsStreamAsync(timeoutCts.Token).ConfigureAwait(false);

            var isText = TextExtensions.Contains(ext);
            var readLimit = isText ? TextPreviewBytes : MaxBytes;
            var (data, exceeded) = await ReadBoundedAsync(
                stream,
                readLimit,
                failIfExceeded: !isText,
                timeoutCts.Token).ConfigureAwait(false);

            if (exceeded)
                return Fail($"file exceeds the {MaxBytes:N0}-byte preview limit");

            if (data.Length == 0)
                return Fail("preview response was empty");

            if (PdfExtensions.Contains(ext))
                return ParsePdfMetadata(data);

            if (isText)
            {
                var decoded = Utf8Replacement.GetString(data);
                return new InlinePreviewResult(
                    Available: true,
                    Error: null,
                    Kind: InlinePreviewKind.Text,
                    Text: SanitizeText(decoded),
                    Image: null,
                    BytesRead: data.Length);
            }

            if (ImageExtensions.Contains(ext))
                return DecodeRasterImage(data, ext);

            return Fail("file type is not supported for inline preview");
        }
        catch (OperationCanceledException)
        {
            return Fail(ct.IsCancellationRequested ? "preview cancelled" : "preview timed out");
        }
        catch (Exception ex)
        {
            return Fail(ShortError(ex.Message));
        }
    }

    private static async Task<(byte[] Data, bool Exceeded)> ReadBoundedAsync(
        Stream stream,
        int limit,
        bool failIfExceeded,
        CancellationToken ct)
    {
        using var buffer = new MemoryStream();
        var chunk = new byte[16 * 1024];

        while (true)
        {
            var toRead = failIfExceeded
                ? chunk.Length
                : Math.Min(chunk.Length, limit - (int)buffer.Length);

            if (toRead <= 0) break;

            var read = await stream.ReadAsync(chunk.AsMemory(0, toRead), ct).ConfigureAwait(false);
            if (read == 0) break;

            if (buffer.Length + read > limit)
            {
                if (failIfExceeded)
                    return (Array.Empty<byte>(), true);

                var remaining = limit - (int)buffer.Length;
                if (remaining > 0)
                    buffer.Write(chunk, 0, remaining);
                break;
            }

            buffer.Write(chunk, 0, read);
        }

        return (buffer.ToArray(), false);
    }

    private static InlinePreviewResult ParsePdfMetadata(byte[] data)
    {
        if (data.Length < 5 || Encoding.ASCII.GetString(data, 0, 5) != "%PDF-")
            return Fail("not a valid PDF file");

        var headLength = Math.Min(data.Length, PdfHeaderInspectBytes);
        var head = Encoding.Latin1.GetString(data, 0, headLength);

        var versionMatch = PdfVersionRegex.Match(head);
        var version = versionMatch.Success ? versionMatch.Groups[1].Value : "unknown";

        var pagesMatch = PdfPagesCountRegex.Match(head);
        var text = pagesMatch.Success
            ? $"PDF {version}, {pagesMatch.Groups[1].Value} page(s) (metadata only; pages are not rendered)"
            : "PDF document (page count unavailable)";

        return new InlinePreviewResult(
            Available: true,
            Error: null,
            Kind: InlinePreviewKind.PdfMetadata,
            Text: text,
            Image: null,
            BytesRead: data.Length);
    }

    private static InlinePreviewResult DecodeRasterImage(byte[] data, string ext)
    {
        using var ms = new MemoryStream(data, writable: false);
        BitmapSource frame = BitmapFrame.Create(ms, BitmapCreateOptions.None, BitmapCacheOption.OnLoad);
        frame.Freeze();

        if (frame.PixelWidth > MaxImageDimension || frame.PixelHeight > MaxImageDimension)
        {
            var scale = Math.Min(
                (double)MaxImageDimension / frame.PixelWidth,
                (double)MaxImageDimension / frame.PixelHeight);
            var scaled = new TransformedBitmap(frame, new ScaleTransform(scale, scale));
            scaled.Freeze();
            frame = scaled;
        }

        var note = ext == ".gif" ? "GIF preview (showing first frame only)." : null;
        return new InlinePreviewResult(
            Available: true,
            Error: null,
            Kind: InlinePreviewKind.Image,
            Text: note,
            Image: frame,
            BytesRead: data.Length);
    }

    private static InlinePreviewResult Fail(string error) =>
        new(false, error, InlinePreviewKind.None, null, null, 0);

    private static string ShortError(string? message)
    {
        if (string.IsNullOrWhiteSpace(message)) return "preview failed";
        return message.Length > 200 ? message[..200] : message;
    }
}
