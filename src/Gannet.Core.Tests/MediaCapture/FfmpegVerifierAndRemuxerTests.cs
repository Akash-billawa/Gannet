using System.Diagnostics;
using System.Security.Cryptography;
using System.Text;
using Gannet.Core.MediaCapture;
using Gannet.Core.Security;
using Xunit;

namespace Gannet.Core.Tests.MediaCapture;

public class FfmpegVerifierAndRemuxerTests
{
    private static string NewRoot()
    {
        var root = Path.Combine(Path.GetTempPath(), "gannet-wp52-ffmpeg-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(root);
        return root;
    }

    [Fact]
    public async Task HashMatchSucceeds_TamperedBinaryAndExpectedHashRefuse()
    {
        var root = NewRoot();
        try
        {
            var binary = Path.Combine(root, "tool.bin");
            var bytes = Encoding.ASCII.GetBytes("safe-test-binary-payload-0123456789");
            await File.WriteAllBytesAsync(binary, bytes);
            var hash = Convert.ToHexString(SHA256.HashData(bytes));
            var verifier = new FfmpegBinaryVerifier();

            var exact = await verifier.VerifyAsync(binary, hash);
            Assert.True(exact.IsVerified, exact.Reason);
            Assert.Equal(hash, exact.ComputedSha256Hex);

            bytes[0] ^= 0x01;
            await File.WriteAllBytesAsync(binary, bytes);
            var tampered = await verifier.VerifyAsync(binary, hash);
            Assert.False(tampered.IsVerified);
            Assert.Equal("ERR_FFMPEG_HASH_MISMATCH", tampered.ErrorCode);

            await File.WriteAllBytesAsync(binary, Encoding.ASCII.GetBytes("safe-test-binary-payload-0123456789"));
            var alteredHash = hash[..^1] + (hash[^1] == '0' ? '1' : '0');
            var badHash = await verifier.VerifyAsync(binary, alteredHash);
            Assert.False(badHash.IsVerified);
            Assert.Equal("ERR_FFMPEG_HASH_MISMATCH", badHash.ErrorCode);
        }
        finally { try { Directory.Delete(root, true); } catch { } }
    }

    [Fact]
    public async Task MalformedExpectedHash_IsRejectedBeforeAnyFileRead()
    {
        var verifier = new FfmpegBinaryVerifier();
        var result = await verifier.VerifyAsync(Path.Combine(NewRoot(), "absent.bin"), "not-a-hash");
        Assert.False(result.IsVerified);
        Assert.Equal("ERR_FFMPEG_HASH_MISMATCH", result.ErrorCode);
    }

    [Fact]
    public async Task JunctionBinaryPath_IsRejectedBeforeSpawning()
    {
        if (!OperatingSystem.IsWindows()) return;
        var root = NewRoot();
        try
        {
            var real = Path.Combine(root, "real");
            var junction = Path.Combine(root, "junction");
            Directory.CreateDirectory(real);
            var binary = Path.Combine(real, "tool.bin");
            var bytes = Encoding.ASCII.GetBytes("junction-test-binary");
            await File.WriteAllBytesAsync(binary, bytes);
            var hash = Convert.ToHexString(SHA256.HashData(bytes));

            var psi = new ProcessStartInfo(Path.Combine(Environment.SystemDirectory, "cmd.exe"))
            {
                UseShellExecute = false,
                CreateNoWindow = true,
                RedirectStandardOutput = true,
                RedirectStandardError = true
            };
            psi.ArgumentList.Add("/c");
            psi.ArgumentList.Add("mklink");
            psi.ArgumentList.Add("/J");
            psi.ArgumentList.Add(junction);
            psi.ArgumentList.Add(real);
            using var process = Process.Start(psi)!;
            await process.WaitForExitAsync();
            if (process.ExitCode != 0) throw new InvalidOperationException("Could not create test junction.");

            var throughJunction = Path.Combine(junction, "tool.bin");
            var result = await new FfmpegBinaryVerifier().VerifyAsync(throughJunction, hash);
            Assert.False(result.IsVerified);
            Assert.Equal("ERR_SYMLINK_BLOCKED", result.ErrorCode);
        }
        finally { try { Directory.Delete(root, true); } catch { } }
    }

    [Fact]
    public async Task RealProcessRunner_UsesArgumentList_AndTimeoutKillsProcessTree()
    {
        var redactor = new LogRedactor();
        var system = Environment.SystemDirectory;
        var runner = new ProcessRunner();

        var ok = await runner.RunAsync(Path.Combine(system, "hostname.exe"), Array.Empty<string>(),
            TimeSpan.FromSeconds(30), redactor, default);
        Assert.Equal(0, ok.ExitCode);
        Assert.False(ok.TimedOut);

        var clock = Stopwatch.StartNew();
        var stalled = await runner.RunAsync(Path.Combine(system, "ping.exe"),
            new[] { "-t", "127.0.0.1" }, TimeSpan.FromSeconds(2), redactor, default);
        clock.Stop();
        Assert.True(stalled.TimedOut);
        Assert.True(clock.Elapsed < TimeSpan.FromSeconds(10), $"kill took {clock.Elapsed}");
    }

    [Fact]
    public async Task RemuxPipeline_LiteralArgumentsMotwBeforeMove_AndStagingCleanup()
    {
        if (!OperatingSystem.IsWindows()) return;
        var root = NewRoot();
        try
        {
            var binary = Path.Combine(root, "tool.bin");
            var binaryBytes = Encoding.ASCII.GetBytes("remux-test-binary");
            await File.WriteAllBytesAsync(binary, binaryBytes);
            var hash = Convert.ToHexString(SHA256.HashData(binaryBytes));

            var input = Path.Combine(root, "video-input.bin");
            await File.WriteAllBytesAsync(input, Encoding.ASCII.GetBytes("input"));
            var payload = RandomNumberGenerator.GetBytes(4096);
            var runner = new WritingRunner(payload);
            var remuxer = new FfmpegRemuxer(binary, hash, runner);
            var request = new RemuxRequest(input, null, root, "video & (1080p).mp4", "mp4", true,
                new Uri("https://example.test/video.mp4"), TimeSpan.FromSeconds(10));

            var result = await remuxer.RemuxAsync(request);
            Assert.True(result.IsSuccess, result.Reason);
            Assert.NotNull(result.OutputPath);
            Assert.Equal(payload, await File.ReadAllBytesAsync(result.OutputPath!));
            Assert.Equal(3, await new MotwWriter().ReadZoneIdAsync(result.OutputPath!));
            Assert.False(File.Exists(Path.Combine(root, "video & (1080p).mp4.rdmpart")));

            Assert.Contains("-hide_banner", runner.Arguments!);
            Assert.Contains("-nostdin", runner.Arguments!);
            Assert.Contains("-c", runner.Arguments!);
            Assert.Contains("-movflags", runner.Arguments!);
            Assert.Contains(runner.Arguments!, a => a.EndsWith("video & (1080p).mp4.rdmpart", StringComparison.Ordinal));
            Assert.Equal(Path.Combine(root, "video & (1080p).mp4.rdmpart"), runner.Arguments![^1]);
        }
        finally { try { Directory.Delete(root, true); } catch { } }
    }

    [Fact]
    public async Task RemuxWithTamperedBinary_NeverSpawnsProcess()
    {
        var root = NewRoot();
        try
        {
            var binary = Path.Combine(root, "tool.bin");
            await File.WriteAllBytesAsync(binary, Encoding.ASCII.GetBytes("good"));
            var hash = Convert.ToHexString(SHA256.HashData(Encoding.ASCII.GetBytes("evil")));
            var runner = new WritingRunner(new byte[] { 1 });
            var remuxer = new FfmpegRemuxer(binary, hash, runner);
            var result = await remuxer.RemuxAsync(new RemuxRequest(Path.Combine(root, "in.bin"), null, root,
                "out.mp4", "mp4", false, null, TimeSpan.FromSeconds(5)));
            Assert.False(result.IsSuccess);
            Assert.Equal("ERR_FFMPEG_HASH_MISMATCH", result.ErrorCode);
            Assert.Empty(runner.Arguments);
        }
        finally { try { Directory.Delete(root, true); } catch { } }
    }

    private sealed class WritingRunner : IProcessRunner
    {
        private readonly byte[] _payload;
        public readonly List<string> Arguments = new();
        public WritingRunner(byte[] payload) => _payload = payload;

        public async Task<ProcessRunResult> RunAsync(string executable, IReadOnlyList<string> arguments,
            TimeSpan timeout, ILogRedactor redactor, CancellationToken ct)
        {
            Arguments.Clear();
            Arguments.AddRange(arguments);
            await File.WriteAllBytesAsync(arguments[^1], _payload, ct);
            return new ProcessRunResult(0, string.Empty, false);
        }
    }
}
