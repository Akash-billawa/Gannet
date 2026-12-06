namespace Gannet.Core.Updates;

public interface IAuthenticodeVerifier
{
    Task<AuthenticodeVerificationResult> VerifyAsync(string filePath, string? expectedThumbprint = null,
        CancellationToken ct = default);
}
