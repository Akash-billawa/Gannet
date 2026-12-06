using System.Buffers;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using Gannet.Core.Security;

namespace Gannet.Core.Updates;

public sealed class UpdateVerifier
{
    private const int MaxManifestBytes = 256 * 1024;
    private const long MaxInstallerBytes = 512L * 1024 * 1024;

    private readonly IReadOnlyDictionary<string, byte[]> _pinnedKeys;
    private readonly TimeProvider _time;
    private readonly IAuthenticodeVerifier _authenticode;
    private readonly ISafeFileGuard _guard;
    private readonly UrlGuard _urlGuard;
    private readonly bool _allowHttp;

    public UpdateVerifier(IReadOnlyDictionary<string, byte[]> pinnedKeys, TimeProvider? timeProvider = null,
        IAuthenticodeVerifier? authenticode = null, ISafeFileGuard? guard = null)
        : this(pinnedKeys, timeProvider, authenticode, guard, false) { }

    internal UpdateVerifier(IReadOnlyDictionary<string, byte[]> pinnedKeys, TimeProvider? timeProvider,
        IAuthenticodeVerifier? authenticode, ISafeFileGuard? guard, bool allowHttp)
    {
        _pinnedKeys = pinnedKeys;
        _time = timeProvider ?? TimeProvider.System;
        _authenticode = authenticode ?? new WindowsAuthenticodeVerifier(guard);
        _guard = guard ?? new SafeFileGuard();
        _urlGuard = new UrlGuard();
        _allowHttp = allowHttp;
    }

    public Task<UpdateCheckResult> VerifyAsync(SignedUpdateEnvelope envelope, string currentVersion,
        string channel = "stable", CancellationToken ct = default)
    {
        if (envelope is null || string.IsNullOrWhiteSpace(envelope.KeyId))
            return Task.FromResult(Failure("ERR_UPDATE_UNTRUSTED_KEY", "This update has no trusted signing key."));
        if (!_pinnedKeys.TryGetValue(envelope.KeyId, out var key) || key.Length != 32)
            return Task.FromResult(Failure("ERR_UPDATE_UNTRUSTED_KEY", "This update uses an untrusted signing key."));

        byte[] payload;
        byte[] signature;
        try
        {
            payload = Convert.FromBase64String(envelope.PayloadBase64);
            signature = Convert.FromBase64String(envelope.SignatureBase64);
        }
        catch (FormatException)
        {
            return Task.FromResult(Failure("ERR_UPDATE_SIGNATURE_INVALID", "The update signature could not be read."));
        }
        if (payload.Length == 0 || payload.Length > MaxManifestBytes)
            return Task.FromResult(Failure("ERR_UPDATE_MANIFEST_TOO_LARGE", "The update description is too large."));
        if (signature.Length != 64)
            return Task.FromResult(Failure("ERR_UPDATE_SIGNATURE_INVALID", "The update signature is invalid."));

        if (!Ed25519Verifier.Verify(key, payload, signature))
            return Task.FromResult(Failure("ERR_UPDATE_SIGNATURE_INVALID", "The update signature is invalid."));

        UpdateManifest manifest;
        try
        {
            manifest = JsonSerializer.Deserialize<UpdateManifest>(payload, new JsonSerializerOptions
            {
                PropertyNameCaseInsensitive = true
            })!;
        }
        catch (JsonException)
        {
            return Task.FromResult(Failure("ERR_UPDATE_SIGNATURE_INVALID", "The update description could not be read."));
        }
        if (manifest is null || !SemanticVersion.TryParse(manifest.Version, out var version)
            || !SemanticVersion.TryParse(currentVersion, out var current))
            return Task.FromResult(Failure("ERR_UPDATE_SIGNATURE_INVALID", "The update description is invalid."));
        if (manifest.ExpiresUtc <= _time.GetUtcNow())
            return Task.FromResult(Failure("ERR_UPDATE_MANIFEST_EXPIRED", "This update offer has expired."));
        if (!string.Equals(manifest.Channel, channel, StringComparison.OrdinalIgnoreCase))
            return Task.FromResult(Failure("ERR_UPDATE_SIGNATURE_INVALID", "This update is for a different channel."));
        if (version < current)
            return Task.FromResult(Failure("ERR_UPDATE_DOWNGRADE_BLOCKED", "This update is older than the installed version."));
        if (version == current)
            return Task.FromResult(new UpdateCheckResult(UpdateCheckOutcome.UpToDate, manifest, null, null));

        if (manifest.InstallerSha256.Length != 64 || manifest.InstallerSha256.Any(c => !Uri.IsHexDigit(c))
            || manifest.InstallerSizeBytes <= 0 || manifest.InstallerSizeBytes > MaxInstallerBytes)
            return Task.FromResult(Failure("ERR_UPDATE_SIGNATURE_INVALID", "The update description is invalid."));

        if (!Uri.TryCreate(manifest.InstallerUrl, UriKind.Absolute, out var installerUri)
            || (!_allowHttp && !installerUri.Scheme.Equals("https", StringComparison.OrdinalIgnoreCase)))
            return Task.FromResult(Failure("ERR_INVALID_URL", "The installer address is not allowed."));
        var urlCheck = _urlGuard.Validate(installerUri.ToString(),
            new UrlValidationContext(UrlSourceKind.ManifestOrGrabber));
        if (!urlCheck.IsAllowed)
            return Task.FromResult(Failure(urlCheck.ErrorCode ?? "ERR_INVALID_URL", "The installer address is not allowed."));

        return Task.FromResult(new UpdateCheckResult(UpdateCheckOutcome.UpdateAvailable, manifest, null, null));
    }

    public Task<StagedUpdateResult> VerifyStagedInstallerAsync(UpdateManifest manifest, string stagedPath,
        string stagingRoot, CancellationToken ct = default)
        => VerifyStagedInstallerAsync(manifest, stagedPath, stagingRoot, requirePublisherSignature: true, ct);

    public async Task<StagedUpdateResult> VerifyStagedInstallerAsync(UpdateManifest manifest, string stagedPath,
        string stagingRoot, bool requirePublisherSignature, CancellationToken ct = default)
    {
        var (result, _) = await VerifyStagedInstallerWithDetailsAsync(
            manifest, stagedPath, stagingRoot, requirePublisherSignature, ct).ConfigureAwait(false);
        return result;
    }

    public async Task<UpdateVerificationResult> VerifyStagedInstallerDetailedAsync(UpdateManifest manifest,
        string stagedPath, string stagingRoot, bool requirePublisherSignature, CancellationToken ct = default,
        bool manifestSignatureVerified = true)
    {
        var (_, details) = await VerifyStagedInstallerWithDetailsAsync(
            manifest, stagedPath, stagingRoot, requirePublisherSignature, ct, manifestSignatureVerified).ConfigureAwait(false);
        return details;
    }

    internal async Task<(StagedUpdateResult Result, UpdateVerificationResult Details)> VerifyStagedInstallerWithDetailsAsync(
        UpdateManifest manifest, string stagedPath, string stagingRoot, bool requirePublisherSignature,
        CancellationToken ct = default, bool manifestSignatureVerified = true)
    {
        try
        {
            var full = _guard.ValidatePathWithinRoot(stagingRoot, stagedPath);
            _guard.AssertNoReparsePointsInPath(stagingRoot, full);
        }
        catch (System.Security.SecurityException)
        {
            TryDelete(stagedPath);
            const string msg = "The staged installer path is not allowed.";
            return (
                new StagedUpdateResult(false, null, "ERR_INVALID_URL", msg),
                new UpdateVerificationResult(false, false, manifestSignatureVerified, PublisherSignatureStatus.Error, msg));
        }

        var info = new FileInfo(stagedPath);
        if (!info.Exists || info.Length != manifest.InstallerSizeBytes)
        {
            TryDelete(stagedPath);
            return (
                new StagedUpdateResult(false, null, "ERR_UPDATE_SIZE_MISMATCH", "The installer size is incorrect."),
                new UpdateVerificationResult(false, false, manifestSignatureVerified, PublisherSignatureStatus.None));
        }

        byte[] hash;
        using (var stream = new FileStream(stagedPath, FileMode.Open, FileAccess.Read,
                   FileShare.ReadWrite | FileShare.Delete, 256 * 1024, FileOptions.Asynchronous))
        {
            hash = await SHA256.HashDataAsync(stream, ct).ConfigureAwait(false);
        }
        var expected = Convert.FromHexString(manifest.InstallerSha256);
        if (!CryptographicOperations.FixedTimeEquals(expected, hash))
        {
            TryDelete(stagedPath);
            return (
                new StagedUpdateResult(false, null, "ERR_UPDATE_HASH_MISMATCH", "The installer does not match its trusted hash."),
                new UpdateVerificationResult(true, false, manifestSignatureVerified, PublisherSignatureStatus.None));
        }

        var authenticode = await _authenticode.VerifyAsync(stagedPath, manifest.ExpectedSignerThumbprint, ct)
            .ConfigureAwait(false);
        var publisherStatus = MapPublisherSignature(authenticode.Status);
        var publisherDetail = authenticode.Detail
            ?? (authenticode.Status == AuthenticodeStatus.Valid ? authenticode.SignerSubject : null);
        var details = new UpdateVerificationResult(true, true, manifestSignatureVerified, publisherStatus, publisherDetail);

        var publisherOk = publisherStatus == PublisherSignatureStatus.Valid
            || (!requirePublisherSignature && publisherStatus == PublisherSignatureStatus.None);
        if (!publisherOk)
        {
            TryDelete(stagedPath);
            return (
                new StagedUpdateResult(false, null, "ERR_UPDATE_AUTHENTICODE_INVALID",
                    authenticode.Detail ?? "The installer is not correctly signed."),
                details);
        }
        return (new StagedUpdateResult(true, stagedPath, null, null), details);
    }

    private static PublisherSignatureStatus MapPublisherSignature(AuthenticodeStatus status) => status switch
    {
        AuthenticodeStatus.Valid => PublisherSignatureStatus.Valid,
        AuthenticodeStatus.Unsigned => PublisherSignatureStatus.None,
        AuthenticodeStatus.InvalidSignature => PublisherSignatureStatus.Invalid,
        AuthenticodeStatus.UntrustedSigner => PublisherSignatureStatus.Untrusted,
        AuthenticodeStatus.UntrustedChain => PublisherSignatureStatus.Untrusted,
        _ => PublisherSignatureStatus.Error
    };

    private static UpdateCheckResult Failure(string code, string message)
        => new(UpdateCheckOutcome.Failed, null, code, message);

    private static void TryDelete(string path)
    {
        for (var attempt = 0; attempt < 5; attempt++)
        {
            try
            {
                if (!File.Exists(path)) return;
                File.SetAttributes(path, FileAttributes.Normal);
                File.Delete(path);
                if (!File.Exists(path)) return;
            }
            catch { }
            System.Threading.Thread.Sleep(20);
        }
    }
}
