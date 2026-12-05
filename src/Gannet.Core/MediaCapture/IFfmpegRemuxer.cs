namespace Gannet.Core.MediaCapture;

public interface IFfmpegRemuxer
{
    Task<FfmpegVerificationResult> VerifyBinaryAsync(string binaryPath, string expectedSha256Hex,
        CancellationToken ct = default);

    Task<RemuxResult> RemuxAsync(RemuxRequest request, CancellationToken ct = default);
}
