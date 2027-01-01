using System.Diagnostics;
using System.Security;
using System.Text;
using Gannet.Core.Processes;
using Gannet.Core.Security;

namespace Gannet.Core.MediaCapture;

internal sealed record ProcessRunResult(int ExitCode, string RedactedStderr, bool TimedOut);

internal interface IProcessRunner
{
    Task<ProcessRunResult> RunAsync(string executable, IReadOnlyList<string> arguments, TimeSpan timeout,
        ILogRedactor redactor, CancellationToken ct);
}

/// <summary>Real out-of-process runner: ArgumentList only, bounded redacted
/// stderr, timeout and cancellation kill with the entire process tree.</summary>
internal sealed class ProcessRunner : IProcessRunner
{
    private const int MaxStderrBytes = 64 * 1024;

    public async Task<ProcessRunResult> RunAsync(string executable, IReadOnlyList<string> arguments,
        TimeSpan timeout, ILogRedactor redactor, CancellationToken ct)
    {
        var psi = SafeChildWorkingDirectory.Apply(new ProcessStartInfo
        {
            FileName = executable,
            UseShellExecute = false,
            CreateNoWindow = true,
            RedirectStandardError = true,
            RedirectStandardOutput = true,
            RedirectStandardInput = false
        });
        foreach (var argument in arguments) psi.ArgumentList.Add(argument);
        if (psi.Arguments.Length != 0) throw new InvalidOperationException("ArgumentList-only process launch required.");

        using var process = new Process { StartInfo = psi };
        process.Start();
        using var linked = CancellationTokenSource.CreateLinkedTokenSource(ct);
        linked.CancelAfter(timeout);
        var stderr = new MemoryStream();
        var readTask = PumpAsync(process.StandardError.BaseStream, stderr, linked.Token);
        var stdoutDrain = process.StandardOutput.ReadToEndAsync();

        var timedOut = false;
        try
        {
            await process.WaitForExitAsync(linked.Token).ConfigureAwait(false);
        }
        catch (OperationCanceledException)
        {
            timedOut = true;
            TryKill(process);
            try { await process.WaitForExitAsync(CancellationToken.None).WaitAsync(TimeSpan.FromSeconds(5)).ConfigureAwait(false); }
            catch { }
        }

        try { await readTask.ConfigureAwait(false); } catch { }
        _ = stdoutDrain;
        var text = Encoding.UTF8.GetString(stderr.ToArray());
        if (Encoding.UTF8.GetByteCount(text) > MaxStderrBytes) text = text[..MaxStderrBytes];
        return new ProcessRunResult(process.HasExited ? process.ExitCode : -1, redactor.Redact(text), timedOut);
    }

    private static async Task PumpAsync(Stream source, MemoryStream destination, CancellationToken ct)
    {
        var buffer = new byte[4096];
        while (destination.Length < MaxStderrBytes)
        {
            var read = await source.ReadAsync(buffer.AsMemory(0, (int)Math.Min(buffer.Length, MaxStderrBytes - destination.Length)), ct)
                .ConfigureAwait(false);
            if (read == 0) break;
            await destination.WriteAsync(buffer.AsMemory(0, read), ct).ConfigureAwait(false);
        }
    }

    private static void TryKill(Process process)
    {
        try { if (!process.HasExited) process.Kill(entireProcessTree: true); }
        catch { }
    }
}

public sealed class FfmpegRemuxer : IFfmpegRemuxer
{
    private readonly FfmpegBinaryVerifier _verifier;
    private readonly ISafeFileGuard _guard;
    private readonly IMotwWriter _motw;
    private readonly ILogRedactor _redactor;
    private readonly IProcessRunner _runner;
    private readonly string _binaryPath;
    private readonly string _expectedSha256;

    public FfmpegRemuxer(string binaryPath, string expectedSha256Hex, ISafeFileGuard? guard = null,
        IMotwWriter? motw = null, ILogRedactor? redactor = null)
        : this(binaryPath, expectedSha256Hex, new ProcessRunner(), guard, motw, redactor) { }

    internal FfmpegRemuxer(string binaryPath, string expectedSha256Hex, IProcessRunner runner,
        ISafeFileGuard? guard = null, IMotwWriter? motw = null, ILogRedactor? redactor = null)
    {
        _binaryPath = binaryPath;
        _expectedSha256 = expectedSha256Hex;
        _runner = runner;
        _verifier = new FfmpegBinaryVerifier(guard);
        _guard = guard ?? new SafeFileGuard();
        _motw = motw ?? new MotwWriter();
        _redactor = redactor ?? new LogRedactor();
    }

    public Task<FfmpegVerificationResult> VerifyBinaryAsync(string binaryPath, string expectedSha256Hex,
        CancellationToken ct = default)
        => _verifier.VerifyAsync(binaryPath, expectedSha256Hex, ct);

    public async Task<RemuxResult> RemuxAsync(RemuxRequest request, CancellationToken ct = default)
    {
        var verification = await VerifyBinaryAsync(_binaryPath, _expectedSha256, ct).ConfigureAwait(false);
        if (!verification.IsVerified)
            return new RemuxResult(false, null, verification.ErrorCode, verification.Reason);

        var root = Path.GetFullPath(request.DestinationDirectory);
        Directory.CreateDirectory(root);
        string staged;
        try
        {
            staged = _guard.ValidatePathWithinRoot(root,
                Path.Combine(root, request.OutputFileName + ".rdmpart"));
            _guard.AssertNoReparsePointsInPath(root, staged);
        }
        catch (SecurityException ex)
        {
            return new RemuxResult(false, null, "ERR_SYMLINK_BLOCKED", ex.Message);
        }

        var arguments = BuildArguments(request, root, staged);
        try
        {
            var run = await _runner.RunAsync(verification.CanonicalBinaryPath!, arguments,
                request.Timeout <= TimeSpan.Zero ? TimeSpan.FromMinutes(5) : request.Timeout,
                _redactor, ct).ConfigureAwait(false);
            if (run.TimedOut) return new RemuxResult(false, null, "ERR_FFMPEG_TIMEOUT", "The media tool took too long.");
            if (run.ExitCode != 0) return new RemuxResult(false, null, "ERR_FFMPEG_FAILED", run.RedactedStderr);
            if (!File.Exists(staged)) return new RemuxResult(false, null, "ERR_FFMPEG_FAILED", "No output was produced.");

            await _motw.WriteInternetZoneAsync(staged, request.OriginUrl, ct: ct).ConfigureAwait(false);
            var final = UniqueDestination(root, request.OutputFileName);
            _guard.SafeAtomicMove(root, staged, final, overwrite: false);
            return new RemuxResult(true, final, null, null);
        }
        catch (OperationCanceledException) { return new RemuxResult(false, null, "ERR_CANCELED", "Remux was canceled."); }
        catch (SecurityException ex) { return new RemuxResult(false, null, "ERR_SYMLINK_BLOCKED", ex.Message); }
        catch (Exception ex) { return new RemuxResult(false, null, "ERR_FFMPEG_FAILED", _redactor.Redact(ex.Message)); }
        finally { TryDelete(staged); }
    }

    private IReadOnlyList<string> BuildArguments(RemuxRequest request, string root, string staged)
    {
        var arguments = new List<string>
        {
            "-hide_banner", "-nostdin", "-y", "-loglevel", "error",
            "-i", _guard.ValidatePathWithinRoot(root, request.VideoInputPath)
        };
        if (request.AudioInputPath is not null)
        {
            arguments.Add("-i");
            arguments.Add(_guard.ValidatePathWithinRoot(root, request.AudioInputPath));
        }
        arguments.Add("-c"); arguments.Add("copy");
        if (request.FastStart && request.OutputFormat.Equals("mp4", StringComparison.OrdinalIgnoreCase))
        {
            arguments.Add("-movflags"); arguments.Add("+faststart");
        }
        arguments.Add("-f"); arguments.Add(request.OutputFormat);
        arguments.Add(staged); // last token may begin with '-' only if the sanitized name does; ArgumentList keeps it literal
        return arguments;
    }

    private static string UniqueDestination(string root, string fileName)
    {
        var candidate = Path.Combine(root, fileName);
        if (!File.Exists(candidate)) return candidate;
        var directory = Path.GetDirectoryName(candidate)!;
        var name = Path.GetFileNameWithoutExtension(fileName);
        var extension = Path.GetExtension(fileName);
        for (var i = 2; ; i++)
        {
            var alternative = Path.Combine(directory, $"{name} ({i}){extension}");
            if (!File.Exists(alternative)) return alternative;
        }
    }

    private static void TryDelete(string path)
    {
        try { if (File.Exists(path)) File.Delete(path); } catch { }
    }
}
