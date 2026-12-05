using System.Security;
using System.Security.Cryptography;
using Gannet.Core.Security;

namespace Gannet.Core.MediaCapture;

/// <summary>Pre-spawn SHA-256 + reparse-point verification for ffmpeg binaries.</summary>
public sealed class FfmpegBinaryVerifier
{
    private const int BufferSize = 256 * 1024;
    private readonly ISafeFileGuard _guard;

    public FfmpegBinaryVerifier(ISafeFileGuard? guard = null) => _guard = guard ?? new SafeFileGuard();

    public async Task<FfmpegVerificationResult> VerifyAsync(string binaryPath, string expectedHex,
        CancellationToken ct = default)
    {
        if (string.IsNullOrWhiteSpace(expectedHex) || expectedHex.Length != 64
            || expectedHex.Any(c => !Uri.IsHexDigit(c)))
            return Failure("ERR_FFMPEG_HASH_MISMATCH", "The expected binary hash is not a 64-character hex string.");

        if (string.IsNullOrWhiteSpace(binaryPath) || !File.Exists(binaryPath))
            return Failure("ERR_FFMPEG_MISSING", "The media tool was not found.");

        var full = Path.GetFullPath(binaryPath);
        try
        {
            var directory = Path.GetDirectoryName(full)!;
            var root = Directory.GetParent(directory)?.FullName ?? directory;
            _guard.AssertNoReparsePointsInPath(root, full);
            using var stream = _guard.OpenSafeFileStream(root, full, FileMode.Open, FileAccess.Read, FileShare.Read);

            var hash = await SHA256.HashDataAsync(stream, ct).ConfigureAwait(false);
            var computed = Convert.ToHexString(hash);
            var expectedBytes = Convert.FromHexString(expectedHex);
            var computedBytes = Convert.FromHexString(computed);
            if (!CryptographicOperations.FixedTimeEquals(expectedBytes, computedBytes))
                return Failure("ERR_FFMPEG_HASH_MISMATCH", "The media tool does not match its trusted hash.", computed);
            return new FfmpegVerificationResult(true, full, computed, null, null);
        }
        catch (SecurityException ex)
        {
            return Failure("ERR_SYMLINK_BLOCKED", ex.Message);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            return Failure("ERR_FFMPEG_MISSING", ex.Message);
        }
    }

    private static FfmpegVerificationResult Failure(string code, string reason, string? computed = null)
        => new(false, null, computed, code, reason);
}
