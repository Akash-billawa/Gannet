using System.Diagnostics;
using System.Globalization;
using System.Text;
using Gannet.Core.Processes;

namespace Gannet.Core.Engine;

// Gannet defers its BitTorrent engine to aria2c (bundled next to the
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

    public static bool IsMagnetUrl(string? uri)
        => uri is not null && uri.StartsWith("magnet:", StringComparison.OrdinalIgnoreCase);

    public readonly record struct Result(
        bool Completed, string? Error, long WrittenBytes, int ExitCode = -1);

    // Verifies a selected payload against its declared sizes and the target
    // root. A single-file selection is expected at <dir>/<fileName>; a
    // multi-file selection is expected to keep aria2's default
    // <dir>/<info name>/<relative path> layout.
    public static Result VerifyPayloadSelection(string targetPath, long expectedPayloadSize,
        IReadOnlyList<TorrentFileInfo>? selectedFiles)
    {
        if (selectedFiles is { Count: > 1 } selection)
        {
            var rootFull = Path.GetFullPath(targetPath);
            var rootPrefix = rootFull.EndsWith(Path.DirectorySeparatorChar)
                ? rootFull
                : rootFull + Path.DirectorySeparatorChar;
            long writtenTotal = 0;
            foreach (var file in selection)
            {
                var relative = file.Path.Replace('/', Path.DirectorySeparatorChar);
                var full = Path.GetFullPath(Path.Combine(rootFull, relative));
                if (!full.StartsWith(rootPrefix, StringComparison.OrdinalIgnoreCase))
                    return new Result(false,
                        $"Selected torrent path escapes the download folder: {file.Path}", 0);
                if (!File.Exists(full))
                    return new Result(false,
                        $"aria2 reported success but the selected file is missing at {full}", 0);
                var actual = new FileInfo(full).Length;
                if (actual != file.Length)
                    return new Result(false,
                        $"Selected file {file.Path} has {actual:N0} bytes, expected {file.Length:N0} bytes", writtenTotal + actual);
                if (LooksLikeTorrentDescriptor(full))
                    return new Result(false,
                        $"The selected file at {full} looks like a torrent descriptor, not the payload.", writtenTotal + actual);
                writtenTotal = checked(writtenTotal + actual);
            }
            return new Result(true, null, writtenTotal);
        }

        if (!File.Exists(targetPath))
            return new Result(false, $"aria2 reported success but the payload file is missing at {targetPath}", 0);

        long written;
        try { written = new FileInfo(targetPath).Length; }
        catch (Exception ex) { return new Result(false, $"Could not read the payload file at {targetPath}: {ex.Message}", 0); }

        var expected = selectedFiles is { Count: 1 } single ? single[0].Length : expectedPayloadSize;
        if (expected >= 0 && written != expected)
            return new Result(false, $"Payload size mismatch: expected {expected:N0} bytes but found {written:N0} bytes", written);

        if (LooksLikeTorrentDescriptor(targetPath))
            return new Result(false, $"The file at {targetPath} looks like a torrent descriptor, not the payload.", written);

        return new Result(true, null, written);
    }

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

    // Cheap identity check for the "the payload target is actually a torrent
    // descriptor" failure mode (a 56 KB bencode file sitting at the .iso
    // path). Returns true for small ASCII/UTF-8 files whose first bytes are
    // bencode and mention announce/info. Real payloads virtually never look
    // like this, and the caller also demands an exact length match before
    // trusting the file.
    public static bool LooksLikeTorrentDescriptor(string path)
    {
        try
        {
            using var stream = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.Read);
            var head = new byte[64];
            var read = stream.Read(head, 0, head.Length);
            if (read < 2) return false;
            var text = Encoding.ASCII.GetString(head, 0, read);
            if (text[0] != 'd') return false; // bencode dictionary
            return text.Contains("announce", StringComparison.Ordinal)
                || text.Contains("info", StringComparison.Ordinal)
                || text.Contains("creation", StringComparison.Ordinal);
        }
        catch
        {
            return false;
        }
    }

    // Maps aria2 exit codes to actionable messages. Exit 13 in particular
    // must explain what collided instead of reporting a bare "code 13".
    // targetPath/existing info is gathered best-effort; missing evidence just
    // omits the clause.
    public static string MapExitCode(int code, string targetPath, long downloaded)
    {
        const string Actions =
            "Pick another filename, or remove or rename the existing file, then try again. " +
            "If a .aria2 control file sits next to it, retrying keeps the verified pieces.";
        string Evidence()
        {
            try
            {
                if (!File.Exists(targetPath))
                    return $"Destination: {targetPath} (no file found there when Gannet checked). The conflict was earlier in the run - a side file such as <name>.iso.torrent from a previous attempt blocks aria2's descriptor save. Retrying now proceeds cleanly; if it persists, pick another filename.";
                var size = new FileInfo(targetPath).Length;
                var aria2 = File.Exists(targetPath + ".aria2") ? " A .aria2 control file is present (resume data)." : "";
                return $"Destination: {targetPath} ({size:N0} bytes).{aria2}";
            }
            catch
            {
                return $"Destination: {targetPath}.";
            }
        }

        return code switch
        {
            1 => $"aria2 reported an unknown error. {Evidence()}",
            2 => $"aria2 timed out. {Evidence()}",
            3 => $"The torrent or a required resource was not found (HTTP 404). {Evidence()}",
            6 => $"A network problem interrupted the transfer. {Evidence()}",
            9 => $"Not enough disk space for the payload. {Evidence()}",
            10 => $"The .aria2 control file's piece length changed during the download. Remove it to restart, or use another filename.",
            12 => $"Another aria2 process is already downloading this torrent (same info hash). Wait for it or stop it, then try again.",
            11 => $"Another aria2 process is already downloading to this file name. Wait for it or stop it, then try again.",
            13 => $"The destination already contains a file. {Evidence()} {Actions}",
            14 => $"aria2 could not rename an existing file to a unique name. {Evidence()} {Actions}",
            16 => $"aria2 could not create or truncate the payload file. {Evidence()} {Actions}",
            17 => $"A file I/O error occurred while writing the payload. {Evidence()} {Actions}",
            18 => $"aria2 could not create the destination directory. {Evidence()}",
            25 => "The .torrent descriptor could not be parsed (bad bencode). Download or refresh the descriptor and try again.",
            26 => "The .torrent file is corrupted or missing required information (info dict). Download or refresh the descriptor and try again.",
            32 => "Torrent piece verification failed (checksum mismatch). The file on disk is NOT the verified payload - delete it and try again.",
            _ => $"aria2c exited with code {code}. {Evidence()}"
        };
    }

    // aria2 writes the selected payload via --select-file + --index-out; the
    // generic -o/--out option is silently ignored for BitTorrent downloads,
    // which is how a descriptor-sized file ended up on disk at the payload
    // path while the real payload landed under the descriptor's internal
    // name. PATH in --index-out is relative to --dir, so the row keeps
    // targetDir + fileName as its own single artifact.
    // allowOverwrite is honoured ONLY for an explicit, user-approved
    // replacement (a row that was told to redownload into an occupied path).
    // It is never set for an ordinary resume or fresh run.
    //
    // --follow-torrent=mem is MANDATORY: aria2 saves a remote .torrent
    // descriptor next to the payload by default, and with our
    // --allow-overwrite=false every RE-RUN of the same row dies with
    // exit 13 while trying to rewrite that descriptor - before the
    // payload even starts. In-memory parsing removes the side file
    // entirely; resume via the .aria2 control file is unaffected.
    // Magnets carry no .torrent file at all; aria2 fetches metadata from
    // peers, then downloads payload. --follow-torrent=mem would make aria2
    // think the metadata itself is the payload (downloads ~127 B and stops),
    // so it is skipped for magnet URLs.
    public static string BuildArguments(string? targetDir, string fileName,
        int payloadIndex, bool allowOverwrite, string descriptorUrl,
        IEnumerable<int>? selectIndices = null,
        TorrentSettings? settings = null, bool isPrivateTorrent = false,
        bool? reverifyOverride = null)
    {
        if (settings is not null)
        {
            return BuildArgumentsForSettings(targetDir, fileName, payloadIndex, allowOverwrite,
                descriptorUrl, selectIndices, settings, isPrivateTorrent, reverifyOverride);
        }

        var args = new StringBuilder();
        var isMagnet = IsMagnetUrl(descriptorUrl);
        args.Append("--dir=").Append(QuoteArg(targetDir ?? ""));
        if (selectIndices is not null)
        {
            var list = selectIndices.Where(i => i > 0).Distinct().OrderBy(i => i).ToList();
            if (list.Count > 0)
            {
                args.Append(" --select-file=").Append(string.Join(",", list));
                // --index-out renames a file. Only pass it when exactly one
                // file is selected — with several, writing every payload to
                // the same fileName would clobber them. Multi-file selections
                // keep aria2's default per-file layout instead.
                if (list.Count == 1)
                {
                    args.Append(" --index-out=").Append(list[0]).Append('=').Append(QuoteArg(fileName));
                }
            }
        }
        else if (payloadIndex > 0)
        {
            var safeIndex = Math.Max(payloadIndex, 1);
            args.Append(" --select-file=").Append(safeIndex);
            args.Append(" --index-out=").Append(safeIndex).Append('=').Append(QuoteArg(fileName));
        }
        if (!isMagnet)
        {
            args.Append(" --follow-torrent=mem");
        }
        args.Append(" --file-allocation=none");
        args.Append(" --auto-file-renaming=false");
        args.Append(" --allow-overwrite=").Append(allowOverwrite ? "true" : "false");
        args.Append(" --check-integrity=true");
        args.Append(" --seed-time=0");
        args.Append(" --max-tries=5");
        args.Append(" --summary-interval=1");
        args.Append(" --console-log-level=warn");
        args.Append(" ").Append(QuoteArg(descriptorUrl));
        return args.ToString();
    }

    private static string BuildArgumentsForSettings(string? targetDir, string fileName,
        int payloadIndex, bool allowOverwrite, string descriptorUrl,
        IEnumerable<int>? selectIndices, TorrentSettings settings, bool isPrivateTorrent,
        bool? reverifyOverride)
    {
        var built = TorrentOptionBuilder.Build(settings, isPrivateTorrent);
        if (built.ValidationErrors.Count > 0)
        {
            throw new InvalidOperationException(string.Join("; ", built.ValidationErrors));
        }

        var options = new Dictionary<string, string>(built.Options, StringComparer.Ordinal);
        var isMagnet = IsMagnetUrl(descriptorUrl);
        if (isMagnet)
        {
            // No descriptor URI exists at add time; the payload job never carries a
            // follow-torrent setting, matching the current magnet behavior.
            options.Remove("follow-torrent");
        }
        else if (!options.ContainsKey("follow-torrent"))
        {
            options["follow-torrent"] = settings.TorrentLinksAsPayload ? "mem" : "false";
        }

        IReadOnlyList<int>? list = null;
        if (selectIndices is not null)
        {
            list = selectIndices.Where(i => i > 0).Distinct().OrderBy(i => i).ToList();
            if (list.Count > 0) options["select-file"] = string.Join(",", list);
        }
        else if (payloadIndex > 0)
        {
            var safeIndex = Math.Max(payloadIndex, 1);
            list = new[] { safeIndex };
            options["select-file"] = safeIndex.ToString();
        }

        if (list is { Count: 1 })
        {
            options["index-out"] = $"{list[0]}={fileName}";
        }
        else if (list is { Count: > 1 })
        {
            options.Remove("index-out");
        }

        options["allow-overwrite"] = allowOverwrite ? "true" : "false";
        if (reverifyOverride.HasValue)
        {
            options["check-integrity"] = reverifyOverride.Value ? "true" : "false";
        }
        else if (!options.ContainsKey("check-integrity"))
        {
            options["check-integrity"] = "true";
        }
        if (!options.ContainsKey("auto-file-renaming")) options["auto-file-renaming"] = "false";
        if (!options.ContainsKey("summary-interval")) options["summary-interval"] = "1";
        if (!options.ContainsKey("console-log-level")) options["console-log-level"] = "warn";
        if (!options.ContainsKey("max-tries")) options["max-tries"] = "5";

        var args = new StringBuilder();
        args.Append("--dir=").Append(QuoteArg(targetDir ?? ""));
        foreach (var pair in options)
        {
            if (string.IsNullOrWhiteSpace(pair.Value)) continue;
            args.Append(" --").Append(pair.Key).Append('=').Append(QuoteArg(pair.Value));
        }
        args.Append(" ").Append(QuoteArg(descriptorUrl));
        return args.ToString();
    }

    public static async Task<Result> RunAsync(
        string aria2cPath,
        string descriptorUrl,
        string targetDir,
        string fileName,
        Action<long, long>? onProgress,
        CancellationToken ct,
        int payloadIndex = 1,
        long expectedPayloadSize = -1,
        bool allowOverwrite = false,
        IEnumerable<int>? selectIndices = null,
        IReadOnlyList<TorrentFileInfo>? expectedSelectedFiles = null,
        TorrentSettings? settings = null, bool isPrivateTorrent = false,
        bool? reverifyOverride = null)
    {
        Directory.CreateDirectory(targetDir);
        var targetPath = Path.Combine(targetDir, fileName);

        var argsText = BuildArguments(targetDir, fileName, payloadIndex, allowOverwrite,
            descriptorUrl, selectIndices, settings, isPrivateTorrent, reverifyOverride);

        var process = new Process
        {
            StartInfo = SafeChildWorkingDirectory.Apply(new ProcessStartInfo(aria2cPath, argsText)
            {
                RedirectStandardOutput = true,
                RedirectStandardError = true,
                UseShellExecute = false,
                CreateNoWindow = true
            }),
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
                // A zero exit from aria2 is necessary but NOT sufficient for
                // Complete. Gate on the artifact(s) itself: the selected
                // payload must exist, have the torrent-declared length and
                // must not be the cached descriptor in disguise.
                if (expectedSelectedFiles is { Count: > 1 } selectionFiles)
                {
                    var rootFull = Path.GetFullPath(targetPath);
                    var rootPrefix = rootFull.EndsWith(Path.DirectorySeparatorChar)
                        ? rootFull
                        : rootFull + Path.DirectorySeparatorChar;
                    long writtenTotal = 0;
                    foreach (var file in selectionFiles)
                    {
                        if (file.Length < 0)
                            return new Result(false,
                                $"Torrent metadata declares a negative length for file {file.Index} ({file.Path}). The download is NOT complete.",
                                0, process.ExitCode);
                        var relative = file.Path.Replace('/', Path.DirectorySeparatorChar);
                        var fileFull = Path.GetFullPath(Path.Combine(rootFull, relative));
                        if (!fileFull.StartsWith(rootPrefix, StringComparison.OrdinalIgnoreCase))
                            return new Result(false,
                                $"Torrent file path escapes the download folder: {file.Path}. The download is NOT complete.",
                                0, process.ExitCode);
                        if (!File.Exists(fileFull))
                            return new Result(false,
                                $"aria2c reported success but the selected file is missing at {fileFull}. The download is NOT complete.",
                                0, process.ExitCode);
                        long fileWritten;
                        try { fileWritten = new FileInfo(fileFull).Length; }
                        catch (Exception ex)
                        {
                            return new Result(false,
                                $"Could not read the selected file at {fileFull}: {ex.Message}",
                                0, process.ExitCode);
                        }
                        if (fileWritten != file.Length)
                            return new Result(false,
                                $"Payload size mismatch: the torrent metadata declares {file.Length:N0} bytes for {file.Path} but the file at {fileFull} is {fileWritten:N0} bytes. The download is NOT complete; do not trust this file.",
                                writtenTotal + fileWritten, process.ExitCode);
                        if (LooksLikeTorrentDescriptor(fileFull))
                            return new Result(false,
                                $"The selected file at {fileFull} looks like a torrent descriptor (bencode), not the payload. The download is NOT complete.",
                                writtenTotal + fileWritten, process.ExitCode);
                        writtenTotal = checked(writtenTotal + fileWritten);
                    }
                    return new Result(true, null, writtenTotal, process.ExitCode);
                }

                if (!File.Exists(targetPath))
                    return new Result(false,
                        $"aria2c reported success but the payload file is missing at {targetPath}.",
                        0, process.ExitCode);

                long written;
                try { written = new FileInfo(targetPath).Length; }
                catch (Exception ex) { return new Result(false, $"Could not read the payload file at {targetPath}: {ex.Message}", 0, process.ExitCode); }

                var expectedSingle = expectedPayloadSize >= 0
                    ? expectedPayloadSize
                    : expectedSelectedFiles is { Count: 1 } singleExpected ? singleExpected[0].Length : -1;
                if (expectedSingle >= 0 && written != expectedSingle)
                    return new Result(false,
                        $"Payload size mismatch: the torrent metadata declares {expectedSingle:N0} bytes but the file at {targetPath} is {written:N0} bytes. The download is NOT complete; do not trust this file.",
                        written, process.ExitCode);

                if (LooksLikeTorrentDescriptor(targetPath))
                    return new Result(false,
                        $"The file at {targetPath} looks like a torrent descriptor (bencode), not the payload. The download is NOT complete.",
                        written, process.ExitCode);

                return new Result(true, null, written, process.ExitCode);
            }
            var mapped = MapExitCode(process.ExitCode, targetPath, downloaded);
            var aria2LastLine = stderr.ToString().Split('\n').Select(l => l.Trim()).LastOrDefault(l => l.Length > 0);
            return new Result(false,
                aria2LastLine is null ? mapped : $"{mapped} aria2 said: {aria2LastLine}",
                downloaded, process.ExitCode);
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
