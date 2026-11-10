using System.Diagnostics;
using System.Globalization;
using System.Text;

namespace ReaDM.Core.Engine;

// ReaDM defers its BitTorrent engine to aria2c (bundled next to the
// executable exactly like yt-dlp.exe and ffmpeg.exe). This spawns aria2c with
// a .torrent descriptor URL, parses a progress line once per second, and
// classifies the outcome by exit code. Pause/resume/cancel keep aria2's own
// .aria2 control file so the partially-verified pieces survive a stop.
//
// Endpoint shape when the torrent contains a single file: aria2 writes
// <outDir>/<outName>; the .aria2 control file sits alongside it with the
// piece bitmap, and it is used for resume across restarts. Cancel cleans both.
public static class BitTorrentDownloader
{
    // How long to wait for aria2c's startup line before declaring failure.
    public const string StreamType = "torrent";

    public readonly record struct Result(
        bool Completed, string? Error, long WrittenBytes);

    // Parses one aria2c summary line such as
    //   [#104e4a 173MiB/712MiB(24%) CN:28 SD:7 DL:36MiB ETA:14s]
    // into (downloaded, total, percent). Returns false if the line does not
    // carry counters (e.g. "FILE: ..." framing lines).
    public static bool TryParseProgressLine(string line,
        out long downloaded, out long total, out double percent)
    {
        downloaded = 0; total = 0; percent = 0;
        if (string.IsNullOrWhiteSpace(line)) return false;
        var m = System.Text.RegularExpressions.Regex.Match(line,
            @"\[#[0-9a-fA-F]+\s+([0-9.]+)\s*(B|[KMGT]i?B)\s*/\s*([0-9.]+)\s*(B|[KMGT]i?B)\s*\(([0-9.]+)%\)");
        if (!m.Success) return false;
        if (!double.TryParse(m.Groups[1].Value, NumberStyles.Float, CultureInfo.InvariantCulture, out var d)) return false;
        if (!double.TryParse(m.Groups[3].Value, NumberStyles.Float, CultureInfo.InvariantCulture, out var t)) return false;
        if (!double.TryParse(m.Groups[5].Value, NumberStyles.Float, CultureInfo.InvariantCulture, out var p)) return false;
        var dU = UnitMultiplier(m.Groups[2].Value.Trim());
        var tU = UnitMultiplier(m.Groups[4].Value.Trim());
        if (dU <= 0 || tU <= 0) return false;
        downloaded = (long)Math.Round(d * dU);
        total = (long)Math.Round(t * tU);
        percent = p;
        return true;
    }

    private static double UnitMultiplier(string unit) => unit switch
    {
        "B" => 1,
        "KiB" => 1024.0,
        "MiB" => 1024.0 * 1024,
        "GiB" => 1024.0 * 1024 * 1024,
        "TiB" => 1024.0 * 1024 * 1024 * 1024,
        "KB" => 1000.0,
        "MB" => 1e6,
        "GB" => 1e9,
        "TB" => 1e12,
        _ => 0
    };

    public static async Task<Result> RunAsync(
        string aria2cPath,
        string descriptorUrl,
        string targetDir,
        string fileName,
        Action<long, long>? onProgress,
        CancellationToken ct)
    {
        Directory.CreateDirectory(targetDir);
        var targetPath = Path.Combine(targetDir, fileName);

        var args = new StringBuilder();
        args.Append("--dir=").Append(QuoteArg(targetDir));
        args.Append(" --out=").Append(QuoteArg(fileName));
        args.Append(" --file-allocation=none");
        args.Append(" --auto-file-renaming=false");
        args.Append(" --allow-overwrite=false");
        args.Append(" --seed-time=0");
        args.Append(" --max-tries=5");
        args.Append(" --summary-interval=1");
        args.Append(" --console-log-level=warn");
        args.Append(" ").Append(QuoteArg(descriptorUrl));

        var process = new Process
        {
            StartInfo = new ProcessStartInfo(aria2cPath, args.ToString())
            {
                RedirectStandardOutput = true,
                RedirectStandardError = true,
                UseShellExecute = false,
                CreateNoWindow = true
            },
            EnableRaisingEvents = true
        };

        long downloaded = 0, total = 0;
        var stderr = new StringBuilder();
        try
        {
            if (!process.Start())
                return new Result(false, "aria2c.exe failed to start.", 0);

            using var outReader = process.StandardOutput;
            using var errReader = process.StandardError;
            _ = ReadStreamAsync(errReader, stderr, ct);
            string? rawLine;
            long lastDownload = 0;
            while (!ct.IsCancellationRequested && (rawLine = await outReader.ReadLineAsync(ct).ConfigureAwait(false)) is not null)
            {
                if (!TryParseProgressLine(rawLine, out var d, out var t, out var p)) continue;
                downloaded = d;
                if (t > 0) total = t;
                onProgress?.Invoke(d, t);
                lastDownload = d;
            }

            // Give the child a few seconds to flush its final lines (the
            // download summary) after the loop breaks.
            try { await process.WaitForExitAsync(ct).ConfigureAwait(false); }
            catch (OperationCanceledException) { /* caller cancels; kill in the catch below */ }

            if (ct.IsCancellationRequested)
            {
                try { process.Kill(true); } catch { /* best effort */ }
                return new Result(false, "Cancelled.", lastDownload);
            }

            if (process.ExitCode == 0)
            {
                var written = 0L;
                if (File.Exists(targetPath)) written = new FileInfo(targetPath).Length;
                return new Result(true, null, written);
            }
            var errTail = stderr.ToString();
            var lastLine = errTail.Split('\n').LastOrDefault(l => l.Trim().Length > 0)?.Trim();
            return new Result(false, lastLine ?? $"aria2c exited with code {process.ExitCode}", downloaded);
        }
        catch (OperationCanceledException)
        {
            try { process.Kill(true); } catch { /* best effort */ }
            return new Result(false, "Cancelled.", downloaded);
        }
        catch (Exception ex)
        {
            return new Result(false, ex.Message, downloaded);
        }
    }

    private static async Task ReadStreamAsync(StreamReader reader, StringBuilder buffer, CancellationToken ct)
    {
        string? line;
        try
        {
            while (!ct.IsCancellationRequested && (line = await reader.ReadLineAsync(ct).ConfigureAwait(false)) is not null)
            {
                if (buffer.Length < 16 << 10) buffer.AppendLine(line);
            }
        }
        catch { /* terminated by process exit */ }
    }

    private static string QuoteArg(string value) =>
        value.IndexOfAny(new[] { ' ', '"', '\t' }) < 0 ? value : "\"" + value.Replace("\\", "\\\\").Replace("\"", "\\\"") + "\"";
}
