using System.Buffers.Binary;
using System.Runtime.InteropServices;
using Gannet.Core.Processes;

namespace Gannet.Core.Engine;

public static class DashMuxer
{
    private const int MfVersion = 0x00020070;
    private const int MfStartupNoSocket = 0x1;
    private const int FirstVideoStream = unchecked((int)0xFFFFFFFC);
    private const int FirstAudioStream = unchecked((int)0xFFFFFFFD);
    private const int EndOfStream = 0x2;
    private static readonly object StartupGate = new();
    private static bool _started;

    public static void Mux(string videoPath, string? audioPath, string outputPath)
    {
        if (string.IsNullOrWhiteSpace(audioPath) || !File.Exists(audioPath))
        {
            try { File.Delete(outputPath); } catch { }
            File.Copy(videoPath, outputPath, overwrite: true);
            return;
        }

        // 0. If FFmpeg is present, use it: it's fastest, handles all codecs/containers (fMP4, TS, AAC, etc.) losslessly
        try
        {
            if (TryMuxWithFfmpeg(videoPath, audioPath, outputPath))
            {
                if (File.Exists(outputPath) && new FileInfo(outputPath).Length > 0)
                {
                    return;
                }
            }
        }
        catch
        {
            // Fall through to native remuxers
        }

        // 1. Try pure ISO-BMFF fragmented MP4 remuxing (fast, lossless, works on all platforms & handles DASH streams without sidx)
        try
        {
            if (TryMuxFragmentedMp4(videoPath, audioPath, outputPath))
            {
                if (File.Exists(outputPath) && new FileInfo(outputPath).Length > 0)
                {
                    return;
                }
            }
        }
        catch
        {
            // If fMP4 remuxing encounters an unexpected layout, fall through to Media Foundation
        }

        // 2. Fall back to Windows Media Foundation
        if (OperatingSystem.IsWindows())
        {
            MuxWithMediaFoundation(videoPath, audioPath, outputPath);
        }
        else
        {
            throw new PlatformNotSupportedException("DASH muxing fallback requires Windows Media Foundation");
        }
    }

    private static bool TryMuxWithFfmpeg(string videoPath, string audioPath, string outputPath)
    {
        try
        {
            var ffmpeg = FindFfmpegPath();
            if (string.IsNullOrEmpty(ffmpeg) || !File.Exists(ffmpeg)) return false;

            var psi = SafeChildWorkingDirectory.Apply(new System.Diagnostics.ProcessStartInfo
            {
                FileName = ffmpeg,
                UseShellExecute = false,
                RedirectStandardOutput = false,
                RedirectStandardError = false,
                CreateNoWindow = true
            });
            psi.ArgumentList.Add("-y");
            psi.ArgumentList.Add("-i");
            psi.ArgumentList.Add(videoPath);
            if (!string.IsNullOrEmpty(audioPath) && File.Exists(audioPath))
            {
                psi.ArgumentList.Add("-i");
                psi.ArgumentList.Add(audioPath);
            }
            psi.ArgumentList.Add("-c");
            psi.ArgumentList.Add("copy");
            psi.ArgumentList.Add("-movflags");
            psi.ArgumentList.Add("+faststart");
            psi.ArgumentList.Add(outputPath);

            using var process = System.Diagnostics.Process.Start(psi);
            if (process == null) return false;

            if (process.WaitForExit(30000) && process.ExitCode == 0 && File.Exists(outputPath) && new FileInfo(outputPath).Length > 0)
            {
                return true;
            }

            try { if (!process.HasExited) process.Kill(); } catch { }
            try { if (File.Exists(outputPath)) File.Delete(outputPath); } catch { }
        }
        catch
        {
            // Ignore and fall through to built-in muxers
        }
        return false;
    }

    private static string? FindFfmpegPath()
    {
        var appDir = AppDomain.CurrentDomain.BaseDirectory;
        var p1 = Path.Combine(appDir, "ffmpeg.exe");
        if (File.Exists(p1)) return p1;

        var localApp = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "Programs", "Gannet", "app", "ffmpeg.exe");
        if (File.Exists(localApp)) return localApp;

        // Resolve the repo payload from the running app/test binary instead of
        // hardcoding a machine-specific checkout path. This works after a repo
        // rename and in CI checkouts with a different absolute root.
        for (var dir = new DirectoryInfo(appDir); dir is not null; dir = dir.Parent)
        {
            var candidate = Path.Combine(dir.FullName, "publish_out", "ffmpeg.exe");
            if (File.Exists(candidate)) return candidate;
        }

        try
        {
            var pTest = Path.GetFullPath(Path.Combine(appDir, "..", "..", "..", "..", "publish_out", "ffmpeg.exe"));
            if (File.Exists(pTest)) return pTest;
        }
        catch { }

        return null;
    }

    public static bool CanExtractAudio() => FindFfmpegPath() is not null;

    public static bool ExtractAudio(string inputPath, string outputPath)
    {
        if (string.IsNullOrWhiteSpace(inputPath) || !File.Exists(inputPath))
        {
            throw new FileNotFoundException("Input media file does not exist", inputPath);
        }

        var dir = Path.GetDirectoryName(outputPath);
        if (!string.IsNullOrEmpty(dir)) Directory.CreateDirectory(dir);

        var ffmpeg = FindFfmpegPath();
        if (string.IsNullOrEmpty(ffmpeg) || !File.Exists(ffmpeg))
        {
            if (string.Equals(Path.GetExtension(inputPath), Path.GetExtension(outputPath), StringComparison.OrdinalIgnoreCase))
            {
                File.Copy(inputPath, outputPath, overwrite: true);
                return true;
            }
            throw new InvalidOperationException(FfmpegRequiredMessage);
        }

        var isMp3 = outputPath.EndsWith(".mp3", StringComparison.OrdinalIgnoreCase);
        var psi = SafeChildWorkingDirectory.Apply(new System.Diagnostics.ProcessStartInfo
        {
            FileName = ffmpeg,
            UseShellExecute = false,
            RedirectStandardOutput = false,
            RedirectStandardError = true,
            CreateNoWindow = true
        });
        psi.ArgumentList.Add("-hide_banner");
        psi.ArgumentList.Add("-loglevel");
        psi.ArgumentList.Add("error");
        psi.ArgumentList.Add("-y");
        psi.ArgumentList.Add("-i");
        psi.ArgumentList.Add(inputPath);
        psi.ArgumentList.Add("-vn");
        if (isMp3)
        {
            psi.ArgumentList.Add("-c:a");
            psi.ArgumentList.Add("libmp3lame");
            psi.ArgumentList.Add("-q:a");
            psi.ArgumentList.Add("2");
        }
        else
        {
            psi.ArgumentList.Add("-c:a");
            psi.ArgumentList.Add("copy");
        }
        psi.ArgumentList.Add(outputPath);

        using var process = System.Diagnostics.Process.Start(psi)
            ?? throw new InvalidOperationException("FFmpeg could not be started for audio extraction.");

        var errors = process.StandardError.ReadToEndAsync();
        if (!process.WaitForExit(180_000))
        {
            try { process.Kill(entireProcessTree: true); } catch { }
            throw new InvalidOperationException("FFmpeg timed out while extracting audio.");
        }

        if (process.ExitCode == 0 && File.Exists(outputPath) && new FileInfo(outputPath).Length > 0)
        {
            return true;
        }

        // If stream copy failed for m4a/aac/wav, retry with standard aac encoder
        if (!isMp3)
        {
            try { if (File.Exists(outputPath)) File.Delete(outputPath); } catch { }
            var retryPsi = SafeChildWorkingDirectory.Apply(new System.Diagnostics.ProcessStartInfo
            {
                FileName = ffmpeg,
                UseShellExecute = false,
                RedirectStandardOutput = false,
                RedirectStandardError = true,
                CreateNoWindow = true
            });
            retryPsi.ArgumentList.Add("-hide_banner");
            retryPsi.ArgumentList.Add("-loglevel");
            retryPsi.ArgumentList.Add("error");
            retryPsi.ArgumentList.Add("-y");
            retryPsi.ArgumentList.Add("-i");
            retryPsi.ArgumentList.Add(inputPath);
            retryPsi.ArgumentList.Add("-vn");
            retryPsi.ArgumentList.Add("-c:a");
            retryPsi.ArgumentList.Add("aac");
            retryPsi.ArgumentList.Add("-b:a");
            retryPsi.ArgumentList.Add("192k");
            retryPsi.ArgumentList.Add(outputPath);

            using var retryProcess = System.Diagnostics.Process.Start(retryPsi);
            if (retryProcess != null && retryProcess.WaitForExit(180_000) && retryProcess.ExitCode == 0 && File.Exists(outputPath) && new FileInfo(outputPath).Length > 0)
            {
                return true;
            }
        }

        var message = errors.GetAwaiter().GetResult().Trim();
        throw new InvalidOperationException($"FFmpeg audio extraction failed (exit {process.ExitCode}): {message}");
    }

    // HLS transport streams cannot be losslessly rewrapped by Media Foundation:
    // its MPEG-TS reader hands the H.264 samples to the MP4 sink in a form the
    // sink rejects at BeginWriting (MF_E_INVALIDMEDIATYPE). A managed remux
    // would need Annex-B to AVCC conversion plus SPS/PPS rewriting, so the
    // stream-copy remux is delegated to the bundled FFmpeg instead.
    public const string FfmpegRequiredMessage =
        "Remuxing a transport stream to MP4 requires FFmpeg. Place ffmpeg.exe next to Gannet or in the Gannet app folder.";

    public static bool CanRemuxToMp4() => FindFfmpegPath() is not null;

    public static bool LooksLikeMp4(string path)
    {
        try
        {
            using var stream = File.OpenRead(path);
            var header = new byte[12];
            if (stream.Read(header, 0, header.Length) < 8) return false;
            return header[4] == (byte)'f' && header[5] == (byte)'t'
                && header[6] == (byte)'y' && header[7] == (byte)'p';
        }
        catch
        {
            return false;
        }
    }

    public static void RemuxToMp4(string inputPath, string outputPath, bool allowFfmpeg = true)
    {
        if (string.IsNullOrWhiteSpace(inputPath) || !File.Exists(inputPath))
        {
            throw new InvalidOperationException("HLS remux input is missing: " + inputPath);
        }

        var ffmpeg = allowFfmpeg ? FindFfmpegPath() : null;
        if (string.IsNullOrEmpty(ffmpeg) || !File.Exists(ffmpeg))
        {
            throw new InvalidOperationException(FfmpegRequiredMessage);
        }

        var psi = SafeChildWorkingDirectory.Apply(new System.Diagnostics.ProcessStartInfo
        {
            FileName = ffmpeg,
            UseShellExecute = false,
            RedirectStandardError = true,
            CreateNoWindow = true
        });
        psi.ArgumentList.Add("-hide_banner");
        psi.ArgumentList.Add("-loglevel");
        psi.ArgumentList.Add("error");
        psi.ArgumentList.Add("-y");
        psi.ArgumentList.Add("-i");
        psi.ArgumentList.Add(inputPath);
        psi.ArgumentList.Add("-c");
        psi.ArgumentList.Add("copy");
        psi.ArgumentList.Add("-movflags");
        psi.ArgumentList.Add("+faststart");
        psi.ArgumentList.Add("-f");
        psi.ArgumentList.Add("mp4");
        psi.ArgumentList.Add(outputPath);

        try
        {
            using var process = System.Diagnostics.Process.Start(psi)
                ?? throw new InvalidOperationException("FFmpeg could not be started for the TS to MP4 remux.");
            var errors = process.StandardError.ReadToEndAsync();
            if (!process.WaitForExit(300_000))
            {
                try { process.Kill(entireProcessTree: true); } catch { }
                throw new InvalidOperationException("FFmpeg timed out while remuxing the transport stream to MP4.");
            }

            var message = errors.GetAwaiter().GetResult().Trim();
            if (process.ExitCode != 0)
            {
                throw new InvalidOperationException(
                    $"FFmpeg failed to remux the transport stream to MP4 (exit {process.ExitCode}): {Trim(message)}");
            }
            if (!File.Exists(outputPath) || new FileInfo(outputPath).Length == 0)
            {
                throw new InvalidOperationException("FFmpeg produced no MP4 output for the transport stream remux.");
            }
            if (!LooksLikeMp4(outputPath))
            {
                throw new InvalidOperationException("FFmpeg output is not an MP4 container.");
            }
        }
        catch
        {
            try { if (File.Exists(outputPath)) File.Delete(outputPath); } catch { }
            throw;
        }

        static string Trim(string value) => value.Length <= 400 ? value : value[..400];
    }

    private static bool TryMuxFragmentedMp4(string videoPath, string audioPath, string outputPath)
    {
        var vBytes = File.ReadAllBytes(videoPath);
        var aBytes = File.ReadAllBytes(audioPath);

        var vBoxes = ScanBoxes(vBytes);
        var aBoxes = ScanBoxes(aBytes);

        var vMoov = vBoxes.FirstOrDefault(b => b.Type == "moov");
        var aMoov = aBoxes.FirstOrDefault(b => b.Type == "moov");
        if (vMoov == null || aMoov == null) return false;

        var vHasMoof = vBoxes.Any(b => b.Type == "moof");
        var aHasMoof = aBoxes.Any(b => b.Type == "moof");
        if (!vHasMoof || !aHasMoof) return false;

        // Extract ftyp from video
        var vFtyp = vBoxes.FirstOrDefault(b => b.Type == "ftyp");
        var ftypBytes = vFtyp != null
            ? vBytes.AsSpan(vFtyp.Offset, vFtyp.Size).ToArray()
            : CreateDefaultFtyp();

        // Parse children of video moov
        var vMoovChildren = ScanChildBoxes(vBytes, vMoov.Offset, vMoov.Size);
        var aMoovChildren = ScanChildBoxes(aBytes, aMoov.Offset, aMoov.Size);

        var vMvhd = vMoovChildren.FirstOrDefault(b => b.Type == "mvhd");
        var vTrak = vMoovChildren.FirstOrDefault(b => b.Type == "trak");
        var aTrak = aMoovChildren.FirstOrDefault(b => b.Type == "trak");
        var vMvex = vMoovChildren.FirstOrDefault(b => b.Type == "mvex");
        var aMvex = aMoovChildren.FirstOrDefault(b => b.Type == "mvex");

        if (vMvhd == null || vTrak == null || aTrak == null) return false;

        // Prepare video mvhd with next_track_id = 3
        var mvhdBytes = vBytes.AsSpan(vMvhd.Offset, vMvhd.Size).ToArray();
        if (mvhdBytes.Length >= 32)
        {
            // next_track_id is the last 4 bytes of mvhd
            BinaryPrimitives.WriteUInt32BigEndian(mvhdBytes.AsSpan(mvhdBytes.Length - 4, 4), 3);
        }

        // Video trak as-is (track_id = 1)
        var vTrakBytes = vBytes.AsSpan(vTrak.Offset, vTrak.Size).ToArray();

        // Audio trak: update track_id to 2 in tkhd
        var aTrakBytes = aBytes.AsSpan(aTrak.Offset, aTrak.Size).ToArray();
        var aTrakChildren = ScanChildBoxes(aTrakBytes, 0, aTrakBytes.Length);
        var aTkhd = aTrakChildren.FirstOrDefault(b => b.Type == "tkhd");
        if (aTkhd != null && aTkhd.Size >= 24)
        {
            var version = aTrakBytes[aTkhd.Offset + 8];
            var trackIdOffset = version == 0 ? aTkhd.Offset + 20 : aTkhd.Offset + 28;
            if (trackIdOffset + 4 <= aTrakBytes.Length)
            {
                BinaryPrimitives.WriteUInt32BigEndian(aTrakBytes.AsSpan(trackIdOffset, 4), 2);
            }
        }

        // Build new mvex containing video trex (track_id 1) and audio trex (track_id 2)
        byte[]? mvexBytes = null;
        if (vMvex != null && aMvex != null)
        {
            var vMvexChildren = ScanChildBoxes(vBytes, vMvex.Offset, vMvex.Size);
            var aMvexChildren = ScanChildBoxes(aBytes, aMvex.Offset, aMvex.Size);
            var vTrex = vMvexChildren.FirstOrDefault(b => b.Type == "trex");
            var aTrex = aMvexChildren.FirstOrDefault(b => b.Type == "trex");

            if (vTrex != null && aTrex != null)
            {
                var vTrexBytes = vBytes.AsSpan(vTrex.Offset, vTrex.Size).ToArray();
                var aTrexBytes = aBytes.AsSpan(aTrex.Offset, aTrex.Size).ToArray();
                if (aTrexBytes.Length >= 16)
                {
                    // trex track_id is at offset 12
                    BinaryPrimitives.WriteUInt32BigEndian(aTrexBytes.AsSpan(12, 4), 2);
                }
                var mvexPayload = new byte[vTrexBytes.Length + aTrexBytes.Length];
                Buffer.BlockCopy(vTrexBytes, 0, mvexPayload, 0, vTrexBytes.Length);
                Buffer.BlockCopy(aTrexBytes, 0, mvexPayload, vTrexBytes.Length, aTrexBytes.Length);
                mvexBytes = CreateBox("mvex", mvexPayload);
            }
        }

        // Assemble unified moov
        var moovPayload = new List<byte>();
        moovPayload.AddRange(mvhdBytes);
        moovPayload.AddRange(vTrakBytes);
        moovPayload.AddRange(aTrakBytes);
        if (mvexBytes != null) moovPayload.AddRange(mvexBytes);
        var newMoovBytes = CreateBox("moov", moovPayload.ToArray());

        // Extract video fragments
        var vFrags = ExtractFragments(vBytes, vBoxes, 1);
        // Extract audio fragments and rewrite track_id to 2 in traf/tfhd
        var aFrags = ExtractFragments(aBytes, aBoxes, 2);

        // Write output
        var tempOut = outputPath + ".remux.tmp";
        try
        {
            using (var fs = new FileStream(tempOut, FileMode.Create, FileAccess.Write, FileShare.None))
            {
                fs.Write(ftypBytes);
                fs.Write(newMoovBytes);

                var maxCount = Math.Max(vFrags.Count, aFrags.Count);
                for (var i = 0; i < maxCount; i++)
                {
                    if (i < vFrags.Count) fs.Write(vFrags[i]);
                    if (i < aFrags.Count) fs.Write(aFrags[i]);
                }
            }

            if (File.Exists(outputPath)) File.Delete(outputPath);
            File.Move(tempOut, outputPath, overwrite: true);
            return true;
        }
        finally
        {
            try { if (File.Exists(tempOut)) File.Delete(tempOut); } catch { }
        }
    }

    private static List<byte[]> ExtractFragments(byte[] data, List<BoxInfo> boxes, uint targetTrackId)
    {
        var frags = new List<byte[]>();
        for (var i = 0; i < boxes.Count; i++)
        {
            var b = boxes[i];
            if (b.Type == "moof")
            {
                var moofBytes = data.AsSpan(b.Offset, b.Size).ToArray();
                if (targetTrackId != 1)
                {
                    // Rewrite track_id in traf -> tfhd
                    var trafChildren = ScanChildBoxes(moofBytes, 0, moofBytes.Length);
                    var traf = trafChildren.FirstOrDefault(c => c.Type == "traf");
                    if (traf != null)
                    {
                        var tfhdChildren = ScanChildBoxes(moofBytes, traf.Offset, traf.Size);
                        var tfhd = tfhdChildren.FirstOrDefault(c => c.Type == "tfhd");
                        if (tfhd != null && tfhd.Size >= 16)
                        {
                            // In tfhd: box header (8) + flags (4) = 12. track_id is at offset 12
                            BinaryPrimitives.WriteUInt32BigEndian(moofBytes.AsSpan(tfhd.Offset + 12, 4), targetTrackId);
                        }
                    }
                }

                // Following box is mdat
                if (i + 1 < boxes.Count && boxes[i + 1].Type == "mdat")
                {
                    var mdat = boxes[i + 1];
                    var mdatBytes = data.AsSpan(mdat.Offset, mdat.Size).ToArray();
                    var combo = new byte[moofBytes.Length + mdatBytes.Length];
                    Buffer.BlockCopy(moofBytes, 0, combo, 0, moofBytes.Length);
                    Buffer.BlockCopy(mdatBytes, 0, combo, moofBytes.Length, mdatBytes.Length);
                    frags.Add(combo);
                    i++; // skip mdat
                }
                else
                {
                    frags.Add(moofBytes);
                }
            }
        }
        return frags;
    }

    private static byte[] CreateDefaultFtyp()
    {
        // isom, minor 1, compatible isom/iso5/mp42
        var payload = new byte[16];
        BinaryPrimitives.WriteUInt32BigEndian(payload.AsSpan(0, 4), 0x69736f6d); // isom
        BinaryPrimitives.WriteUInt32BigEndian(payload.AsSpan(4, 4), 1);          // minor version 1
        BinaryPrimitives.WriteUInt32BigEndian(payload.AsSpan(8, 4), 0x69736f6d); // isom
        BinaryPrimitives.WriteUInt32BigEndian(payload.AsSpan(12, 4), 0x69736f35); // iso5
        return CreateBox("ftyp", payload);
    }

    private static byte[] CreateBox(string type, byte[] payload)
    {
        var totalSize = payload.Length + 8;
        var box = new byte[totalSize];
        BinaryPrimitives.WriteUInt32BigEndian(box.AsSpan(0, 4), (uint)totalSize);
        box[4] = (byte)type[0];
        box[5] = (byte)type[1];
        box[6] = (byte)type[2];
        box[7] = (byte)type[3];
        Buffer.BlockCopy(payload, 0, box, 8, payload.Length);
        return box;
    }

    private sealed class BoxInfo
    {
        public string Type { get; }
        public int Offset { get; }
        public int Size { get; }
        public int HeaderLength { get; }

        public BoxInfo(string type, int offset, int size, int headerLength)
        {
            Type = type;
            Offset = offset;
            Size = size;
            HeaderLength = headerLength;
        }
    }

    private static List<BoxInfo> ScanBoxes(byte[] data)
    {
        return ScanChildBoxes(data, 0, data.Length);
    }

    private static List<BoxInfo> ScanChildBoxes(byte[] data, int start, int length)
    {
        var list = new List<BoxInfo>();
        var offset = start == 0 ? 0 : start + 8; // if container box, children start after 8-byte header
        if (start == 0 && length == data.Length) offset = 0;
        var end = start + length;

        while (offset + 8 <= end && offset + 8 <= data.Length)
        {
            var size = (long)BinaryPrimitives.ReadUInt32BigEndian(data.AsSpan(offset, 4));
            var type = System.Text.Encoding.ASCII.GetString(data, offset + 4, 4);
            var headerLen = 8;
            if (size == 1)
            {
                if (offset + 16 > end || offset + 16 > data.Length) break;
                size = (long)BinaryPrimitives.ReadUInt64BigEndian(data.AsSpan(offset + 8, 8));
                headerLen = 16;
            }
            else if (size == 0)
            {
                size = end - offset;
            }

            if (size < headerLen || offset + size > end || offset + size > data.Length) break;
            list.Add(new BoxInfo(type, offset, (int)size, headerLen));
            offset += (int)size;
        }
        return list;
    }

    private static void MuxWithMediaFoundation(string videoPath, string? audioPath, string outputPath)
    {
        // Media Foundation and the COM marshalling below are Windows-only.
        if (!OperatingSystem.IsWindows())
            throw new PlatformNotSupportedException("DASH remuxing requires Windows Media Foundation.");
        EnsureStartup();

        IntPtr videoPointer = IntPtr.Zero;
        IntPtr audioPointer = IntPtr.Zero;
        IntPtr sinkPointer = IntPtr.Zero;
        IntPtr videoTypePointer = IntPtr.Zero;
        IntPtr audioTypePointer = IntPtr.Zero;
        IMFSourceReader? videoReader = null;
        IMFSourceReader? audioReader = null;
        IMFSinkWriter? sink = null;
        try
        {
            Check(MFCreateSourceReaderFromURL(videoPath, IntPtr.Zero, out videoPointer), "create video reader");
            videoReader = (IMFSourceReader)Marshal.GetObjectForIUnknown(videoPointer);
            if (audioPath is not null)
            {
                Check(MFCreateSourceReaderFromURL(audioPath, IntPtr.Zero, out audioPointer), "create audio reader");
                audioReader = (IMFSourceReader)Marshal.GetObjectForIUnknown(audioPointer);
            }

            try
            {
                File.Delete(outputPath);
            }
            catch (FileNotFoundException)
            {
            }
            Check(MFCreateSinkWriterFromURL(outputPath, IntPtr.Zero, IntPtr.Zero, out sinkPointer), "create sink writer");
            sink = (IMFSinkWriter)Marshal.GetObjectForIUnknown(sinkPointer);

            videoReader.GetNativeMediaType(FirstVideoStream, 0, out videoTypePointer);
            sink.AddStream(videoTypePointer, out var videoIndex);
            sink.SetInputMediaType(videoIndex, videoTypePointer, IntPtr.Zero);
            int audioIndex = -1;
            if (audioReader is not null)
            {
                audioReader.GetNativeMediaType(FirstAudioStream, 0, out audioTypePointer);
                sink.AddStream(audioTypePointer, out audioIndex);
                sink.SetInputMediaType(audioIndex, audioTypePointer, IntPtr.Zero);
            }
            sink.BeginWriting();

            var videoDone = false;
            var audioDone = audioReader is null;
            var videoSamples = 0L;
            var audioSamples = 0L;
            var guard = 0;
            while (!videoDone || !audioDone)
            {
                if (++guard > 200_000) throw new InvalidOperationException("DASH muxing did not finish");
                if (!videoDone)
                {
                    var hr = videoReader.ReadSample(FirstVideoStream, 0, out _, out var flags, out _, out var sample);
                    Check(hr, "read video sample");
                    var finish = (flags & EndOfStream) != 0;
                    if (sample != IntPtr.Zero)
                    {
                        try
                        {
                            sink.WriteSample(videoIndex, sample);
                            videoSamples++;
                        }
                        finally
                        {
                            Marshal.Release(sample);
                        }
                    }
                    if (finish) videoDone = true;
                }
                if (!audioDone && audioReader is not null)
                {
                    var hr = audioReader.ReadSample(FirstAudioStream, 0, out _, out var flags, out _, out var sample);
                    Check(hr, "read audio sample");
                    var finish = (flags & EndOfStream) != 0;
                    if (sample != IntPtr.Zero)
                    {
                        try
                        {
                            sink.WriteSample(audioIndex, sample);
                            audioSamples++;
                        }
                        finally
                        {
                            Marshal.Release(sample);
                        }
                    }
                    if (finish) audioDone = true;
                }
            }
            if (videoSamples == 0 && audioSamples == 0)
            {
                throw new InvalidOperationException("DASH muxing produced no samples");
            }
            sink.Finalize_();
        }
        finally
        {
            Release(ref videoTypePointer);
            Release(ref audioTypePointer);
            Release(ref videoPointer);
            Release(ref audioPointer);
            Release(ref sinkPointer);
        }
    }

    private static void EnsureStartup()
    {
        lock (StartupGate)
        {
            if (_started) return;
            Check(MFStartup(MfVersion, MfStartupNoSocket), "Media Foundation startup");
            _started = true;
        }
    }

    private static void Check(int hr, string operation)
    {
        if (hr < 0) throw new COMException(operation + " failed", hr);
    }

    private static void Release(ref IntPtr pointer)
    {
        if (pointer == IntPtr.Zero) return;
        Marshal.Release(pointer);
        pointer = IntPtr.Zero;
    }

    [DllImport("mfplat.dll", ExactSpelling = true)]
    private static extern int MFStartup(int version, int flags);

    [DllImport("mfreadwrite.dll", CharSet = CharSet.Unicode, ExactSpelling = true)]
    private static extern int MFCreateSourceReaderFromURL(string url, IntPtr attributes, out IntPtr reader);

    [DllImport("mfreadwrite.dll", CharSet = CharSet.Unicode, ExactSpelling = true)]
    private static extern int MFCreateSinkWriterFromURL(string url, IntPtr byteStream, IntPtr attributes, out IntPtr writer);

    [ComImport]
    [Guid("70AE66F2-C809-4E4F-8915-BDCB406B7993")]
    [InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    private interface IMFSourceReader
    {
        void GetStreamSelection(int streamIndex, [MarshalAs(UnmanagedType.Bool)] out bool selected);
        void SetStreamSelection(int streamIndex, [MarshalAs(UnmanagedType.Bool)] bool selected);
        void GetNativeMediaType(int streamIndex, int mediaTypeIndex, out IntPtr mediaType);
        void GetCurrentMediaType(int streamIndex, out IntPtr mediaType);
        void SetCurrentMediaType(int streamIndex, IntPtr mediaType);
        void SetCurrentPosition(ref Guid timeFormat, IntPtr position);
        [PreserveSig]
        int ReadSample(int streamIndex, int controlFlags, out int actualStreamIndex, out int streamFlags, out long timestamp, out IntPtr sample);
    }

    [ComImport]
    [Guid("3137F1CD-FE5E-4805-A5D8-FB477448CB3D")]
    [InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    private interface IMFSinkWriter
    {
        void AddStream(IntPtr targetMediaType, out int streamIndex);
        void SetInputMediaType(int streamIndex, IntPtr inputMediaType, IntPtr encodingParameters);
        void BeginWriting();
        void WriteSample(int streamIndex, IntPtr sample);
        void SendStreamTick(int streamIndex, long timestamp);
        void PlaceMarker(int streamIndex, IntPtr context);
        void NotifyEndOfSegment(int streamIndex);
        void Flush(int streamIndex);
        void Finalize_();
    }
}
