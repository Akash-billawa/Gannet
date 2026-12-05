using System.Diagnostics;
using Gannet.Core.Engine;

namespace Gannet.Core.Tests;

public class DashMuxerTests
{
    private static string FixturePath =>
        Path.Combine(AppContext.BaseDirectory, "Assets", "Media", "hls-sample.ts");

    [Fact]
    public void LooksLikeMp4_Rejects_Transport_Stream_And_Accepts_Ftyp()
    {
        Assert.False(DashMuxer.LooksLikeMp4(FixturePath));

        var fake = Path.Combine(Path.GetTempPath(), $"gannet-mp4-{Guid.NewGuid():N}.mp4");
        try
        {
            File.WriteAllBytes(fake, [0, 0, 0, 24, (byte)'f', (byte)'t', (byte)'y', (byte)'p', 0, 0, 0, 0]);
            Assert.True(DashMuxer.LooksLikeMp4(fake));

            File.WriteAllBytes(fake, [0, 0, 0, 24]);
            Assert.False(DashMuxer.LooksLikeMp4(fake));
        }
        finally
        {
            try { File.Delete(fake); } catch { }
        }
    }

    [Fact]
    public void RemuxToMp4_Without_Ffmpeg_Fails_Fast_And_Writes_Nothing()
    {
        var output = Path.Combine(Path.GetTempPath(), $"gannet-mp4-{Guid.NewGuid():N}.mp4");
        try
        {
            var error = Assert.Throws<InvalidOperationException>(
                () => DashMuxer.RemuxToMp4(FixturePath, output, allowFfmpeg: false));
            Assert.Contains("FFmpeg", error.Message);
            Assert.False(File.Exists(output));
        }
        finally
        {
            try { File.Delete(output); } catch { }
        }
    }

    [Fact]
    public void RemuxToMp4_Missing_Input_Throws()
    {
        var missing = Path.Combine(Path.GetTempPath(), $"gannet-missing-{Guid.NewGuid():N}.ts");
        var output = Path.Combine(Path.GetTempPath(), $"gannet-mp4-{Guid.NewGuid():N}.mp4");
        var error = Assert.Throws<InvalidOperationException>(
            () => DashMuxer.RemuxToMp4(missing, output, allowFfmpeg: false));
        Assert.Contains("missing", error.Message, StringComparison.OrdinalIgnoreCase);
        Assert.False(File.Exists(output));
    }

    [Fact]
    public async Task RemuxToMp4_Produces_A_Playable_Ftyp_First_Mp4()
    {
        var ffmpeg = Ffmpeg();
        if (ffmpeg is null) return; // FFmpeg ships with the app; skip on bare machines.

        var input = Path.Combine(Path.GetTempPath(), $"gannet-ts-{Guid.NewGuid():N}.ts");
        var output = Path.Combine(Path.GetTempPath(), $"gannet-mp4-{Guid.NewGuid():N}.mp4");
        try
        {
            File.Copy(FixturePath, input);
            DashMuxer.RemuxToMp4(input, output);

            Assert.True(File.Exists(output));
            Assert.True(new FileInfo(output).Length > 0);
            Assert.True(DashMuxer.LooksLikeMp4(output));
            await AssertDecodesAsync(ffmpeg, output);
        }
        finally
        {
            try { File.Delete(input); } catch { }
            try { File.Delete(output); } catch { }
        }
    }

    private static string? Ffmpeg()
    {
        var candidates = new List<string>
        {
            Path.Combine(AppContext.BaseDirectory, "ffmpeg.exe"),
            Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
                "Programs", "Gannet", "app", "ffmpeg.exe")
        };
        for (var dir = new DirectoryInfo(AppContext.BaseDirectory); dir is not null; dir = dir.Parent)
            candidates.Add(Path.Combine(dir.FullName, "publish_out", "ffmpeg.exe"));
        return candidates.FirstOrDefault(File.Exists);
    }

    private static async Task AssertDecodesAsync(string ffmpeg, string path)
    {
        var psi = new ProcessStartInfo
        {
            FileName = ffmpeg,
            UseShellExecute = false,
            RedirectStandardError = true,
            RedirectStandardOutput = true,
            CreateNoWindow = true
        };
        psi.ArgumentList.Add("-hide_banner");
        psi.ArgumentList.Add("-loglevel");
        psi.ArgumentList.Add("error");
        psi.ArgumentList.Add("-i");
        psi.ArgumentList.Add(path);
        psi.ArgumentList.Add("-f");
        psi.ArgumentList.Add("null");
        psi.ArgumentList.Add("-");

        using var process = Process.Start(psi) ?? throw new InvalidOperationException("FFmpeg did not start");
        var errors = await process.StandardError.ReadToEndAsync();
        await process.WaitForExitAsync();
        Assert.True(process.ExitCode == 0, errors);
        Assert.True(string.IsNullOrWhiteSpace(errors), errors);
    }
}
