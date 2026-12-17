using System.Text;
using System.Text.Json;
using Gannet.Core.Security;
using Gannet.Core.Tests.Persistence;
using Gannet.Core.Updates;
using Xunit;

namespace Gannet.Core.Tests.Updates;

public class UpdateVerifierTests
{
    private static readonly byte[] Seed = Convert.FromHexString("9d61b19deffd5a60ba844af492ec2cc44449c5697b326919703bac031cae7f60");
    private static readonly byte[] PublicKey = Ed25519TestSigner.PublicKey(Seed);
    private const string KeyId = "test-release-key";

    private static UpdateVerifier NewVerifier(FakeTimeProvider clock, IAuthenticodeVerifier? auth = null,
        bool allowHttp = false)
        => new(new Dictionary<string, byte[]> { [KeyId] = PublicKey }, clock, auth, null, allowHttp);

    private static SignedUpdateEnvelope Sign(UpdateManifest manifest, string keyId = KeyId)
    {
        var payload = JsonSerializer.SerializeToUtf8Bytes(manifest);
        return new SignedUpdateEnvelope(keyId,
            Convert.ToBase64String(Ed25519TestSigner.Sign(Seed, payload)),
            Convert.ToBase64String(payload));
    }

    private static UpdateManifest Manifest(string version = "2.0.0", string? expires = null, string channel = "stable")
        => new(version, channel, DateTimeOffset.Parse("2026-11-25T00:00:00Z"),
            DateTimeOffset.Parse(expires ?? "2027-01-01T00:00:00Z"), "Great new features.",
            "https://updates.example.test/installer.exe",
            Convert.ToHexString(System.Security.Cryptography.SHA256.HashData(Encoding.UTF8.GetBytes("installer"))),
            Encoding.UTF8.GetByteCount("installer"));

    [Fact]
    public async Task ValidSignedManifest_HigherVersion_IsAccepted()
    {
        var clock = new FakeTimeProvider(new DateTimeOffset(2026, 11, 25, 12, 0, 0, TimeSpan.Zero));
        var result = await NewVerifier(clock).VerifyAsync(Sign(Manifest()), "1.5.0");
        Assert.Equal(UpdateCheckOutcome.UpdateAvailable, result.Outcome);
        Assert.Equal("2.0.0", result.Manifest!.Version);
    }

    [Fact]
    public async Task TamperedPayloadOrUnknownKey_IsRejected()
    {
        var clock = new FakeTimeProvider(new DateTimeOffset(2026, 11, 25, 12, 0, 0, TimeSpan.Zero));
        var envelope = Sign(Manifest());
        var bytes = Convert.FromBase64String(envelope.PayloadBase64);
        bytes[10] ^= 0x01;
        var tampered = envelope with { PayloadBase64 = Convert.ToBase64String(bytes) };
        var result = await NewVerifier(clock).VerifyAsync(tampered, "1.5.0");
        Assert.Equal("ERR_UPDATE_SIGNATURE_INVALID", result.ErrorCode);

        result = await NewVerifier(clock).VerifyAsync(envelope with { KeyId = "rogue" }, "1.5.0");
        Assert.Equal("ERR_UPDATE_UNTRUSTED_KEY", result.ErrorCode);
    }

    [Fact]
    public async Task DowngradeEqualVersionExpiryAndChannel_AreRejectedOrNoOp()
    {
        var clock = new FakeTimeProvider(new DateTimeOffset(2026, 11, 25, 12, 0, 0, TimeSpan.Zero));
        var verifier = NewVerifier(clock);
        Assert.Equal("ERR_UPDATE_DOWNGRADE_BLOCKED",
            (await verifier.VerifyAsync(Sign(Manifest("1.4.0")), "1.5.0")).ErrorCode);
        Assert.Equal(UpdateCheckOutcome.UpToDate,
            (await verifier.VerifyAsync(Sign(Manifest("1.5.0")), "1.5.0")).Outcome);
        Assert.Equal("ERR_UPDATE_MANIFEST_EXPIRED",
            (await verifier.VerifyAsync(Sign(Manifest(expires: "2026-11-25T00:00:00Z")), "1.5.0")).ErrorCode);
        Assert.Equal("ERR_UPDATE_SIGNATURE_INVALID",
            (await verifier.VerifyAsync(Sign(Manifest(channel: "beta")), "1.5.0")).ErrorCode);
    }

    [Fact]
    public async Task StagedInstaller_SizeHashAndAuthenticodeFailures_DeleteFile()
    {
        if (!OperatingSystem.IsWindows()) return;
        var clock = new FakeTimeProvider(new DateTimeOffset(2026, 11, 25, 12, 0, 0, TimeSpan.Zero));
        var staging = Path.Combine(Path.GetTempPath(), "gannet-wp61-stage-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(staging);
        try
        {
            var verifier = NewVerifier(clock, new FakeAuthenticode(AuthenticodeStatus.Valid));
            var manifest = Manifest();
            var payload = Encoding.UTF8.GetBytes("installer");
            var path = Path.Combine(staging, "candidate.exe");
            await File.WriteAllBytesAsync(path, payload);
            Assert.True((await verifier.VerifyStagedInstallerAsync(manifest, path, staging)).IsSuccess);

            await File.WriteAllBytesAsync(path, Encoding.UTF8.GetBytes("short"));
            var wrongSize = await verifier.VerifyStagedInstallerAsync(manifest, path, staging);
            Assert.Equal("ERR_UPDATE_SIZE_MISMATCH", wrongSize.ErrorCode);
            Assert.False(File.Exists(path));

            await File.WriteAllBytesAsync(path, Encoding.UTF8.GetBytes("badconten"));
            var wrongHash = await verifier.VerifyStagedInstallerAsync(manifest, path, staging);
            Assert.Equal("ERR_UPDATE_HASH_MISMATCH", wrongHash.ErrorCode);
            await Task.Delay(50);
            Assert.False(File.Exists(path));

            await File.WriteAllBytesAsync(path, payload);
            var badAuth = await NewVerifier(clock, new FakeAuthenticode(AuthenticodeStatus.InvalidSignature))
                .VerifyStagedInstallerAsync(manifest, path, staging);
            Assert.Equal("ERR_UPDATE_AUTHENTICODE_INVALID", badAuth.ErrorCode);
            Assert.False(File.Exists(path));
        }
        finally { try { Directory.Delete(staging, true); } catch { } }
    }

    [Fact]
    public async Task UnsignedPublisher_AllowedOnlyWhenPublisherSignatureNotRequired_StillFailClosedOnSizeAndHash()
    {
        if (!OperatingSystem.IsWindows()) return;
        var clock = new FakeTimeProvider(new DateTimeOffset(2026, 11, 25, 12, 0, 0, TimeSpan.Zero));
        var staging = Path.Combine(Path.GetTempPath(), "gannet-wp61-unsigned-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(staging);
        try
        {
            var manifest = Manifest();
            var payload = Encoding.UTF8.GetBytes("installer");
            var path = Path.Combine(staging, "candidate.exe");

            var unsignedVerifier = NewVerifier(clock, new FakeAuthenticode(AuthenticodeStatus.Unsigned));

            await File.WriteAllBytesAsync(path, payload);
            var requiredFail = await unsignedVerifier.VerifyStagedInstallerAsync(
                manifest, path, staging, requirePublisherSignature: true);
            Assert.False(requiredFail.IsSuccess);
            Assert.Equal("ERR_UPDATE_AUTHENTICODE_INVALID", requiredFail.ErrorCode);
            Assert.False(File.Exists(path));

            await File.WriteAllBytesAsync(path, payload);
            var optionalPass = await unsignedVerifier.VerifyStagedInstallerAsync(
                manifest, path, staging, requirePublisherSignature: false);
            Assert.True(optionalPass.IsSuccess, optionalPass.Reason);
            Assert.True(File.Exists(path));

            var detailed = await unsignedVerifier.VerifyStagedInstallerDetailedAsync(
                manifest, path, staging, requirePublisherSignature: false);
            Assert.True(detailed.SizeOk);
            Assert.True(detailed.Sha256Ok);
            Assert.True(detailed.ManifestSignatureOk);
            Assert.Equal(PublisherSignatureStatus.None, detailed.PublisherSignature);

            // Size and SHA-256 remain fail-closed even when requirePublisherSignature is false.
            await File.WriteAllBytesAsync(path, Encoding.UTF8.GetBytes("short"));
            var sizeFail = await unsignedVerifier.VerifyStagedInstallerAsync(
                manifest, path, staging, requirePublisherSignature: false);
            Assert.Equal("ERR_UPDATE_SIZE_MISMATCH", sizeFail.ErrorCode);
            Assert.False(File.Exists(path));

            await File.WriteAllBytesAsync(path, Encoding.UTF8.GetBytes("badconten"));
            var hashFail = await unsignedVerifier.VerifyStagedInstallerAsync(
                manifest, path, staging, requirePublisherSignature: false);
            Assert.Equal("ERR_UPDATE_HASH_MISMATCH", hashFail.ErrorCode);
            Assert.False(File.Exists(path));
        }
        finally { try { Directory.Delete(staging, true); } catch { } }
    }

    [Theory]
    [InlineData(AuthenticodeStatus.Valid, PublisherSignatureStatus.Valid, false, true)]
    [InlineData(AuthenticodeStatus.Unsigned, PublisherSignatureStatus.None, false, true)]
    [InlineData(AuthenticodeStatus.Unsigned, PublisherSignatureStatus.None, true, false)]
    [InlineData(AuthenticodeStatus.InvalidSignature, PublisherSignatureStatus.Invalid, false, false)]
    [InlineData(AuthenticodeStatus.UntrustedSigner, PublisherSignatureStatus.Untrusted, false, false)]
    [InlineData(AuthenticodeStatus.UntrustedChain, PublisherSignatureStatus.Untrusted, false, false)]
    [InlineData(AuthenticodeStatus.Error, PublisherSignatureStatus.Error, false, false)]
    public async Task PublisherSignatureMapping_AndPolicyEnforcement(
        AuthenticodeStatus authStatus, PublisherSignatureStatus expectedStatus,
        bool requirePublisherSignature, bool expectSuccess)
    {
        if (!OperatingSystem.IsWindows()) return;
        var clock = new FakeTimeProvider(new DateTimeOffset(2026, 11, 25, 12, 0, 0, TimeSpan.Zero));
        var staging = Path.Combine(Path.GetTempPath(), "gannet-wp61-map-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(staging);
        try
        {
            var manifest = Manifest();
            var path = Path.Combine(staging, "candidate.exe");
            await File.WriteAllBytesAsync(path, Encoding.UTF8.GetBytes("installer"));

            var verifier = NewVerifier(clock, new FakeAuthenticode(authStatus));
            var detailed = await verifier.VerifyStagedInstallerDetailedAsync(
                manifest, path, staging, requirePublisherSignature);
            Assert.Equal(expectedStatus, detailed.PublisherSignature);
            Assert.Equal(expectSuccess, File.Exists(path));
        }
        finally { try { Directory.Delete(staging, true); } catch { } }
    }

    [Fact]
    public async Task NumericVersionComparison_PatchAndMinorRollovers_EnforceNumericOrdering()
    {
        var clock = new FakeTimeProvider(new DateTimeOffset(2026, 11, 25, 12, 0, 0, TimeSpan.Zero));
        var verifier = NewVerifier(clock);

        var patchRollover = await verifier.VerifyAsync(Sign(Manifest("1.0.10")), "1.0.9");
        Assert.Equal(UpdateCheckOutcome.UpdateAvailable, patchRollover.Outcome);

        var minorRollover = await verifier.VerifyAsync(Sign(Manifest("1.1.0")), "1.0.10");
        Assert.Equal(UpdateCheckOutcome.UpdateAvailable, minorRollover.Outcome);

        var downgrade = await verifier.VerifyAsync(Sign(Manifest("1.0.9")), "1.0.10");
        Assert.Equal(UpdateCheckOutcome.Failed, downgrade.Outcome);
        Assert.Equal("ERR_UPDATE_DOWNGRADE_BLOCKED", downgrade.ErrorCode);
    }

    [Fact]
    public async Task PrereleaseManifestVersion_IsRejectedAndNotOfferedAsUpdate()
    {
        var clock = new FakeTimeProvider(new DateTimeOffset(2026, 11, 25, 12, 0, 0, TimeSpan.Zero));
        var result = await NewVerifier(clock).VerifyAsync(Sign(Manifest("1.1.0-rc1")), "1.0.9");
        Assert.NotEqual(UpdateCheckOutcome.UpdateAvailable, result.Outcome);
        Assert.Equal(UpdateCheckOutcome.Failed, result.Outcome);
        Assert.Equal("ERR_UPDATE_SIGNATURE_INVALID", result.ErrorCode);
    }

    private sealed class FakeAuthenticode : IAuthenticodeVerifier
    {
        private readonly AuthenticodeStatus _status;
        public FakeAuthenticode(AuthenticodeStatus status) => _status = status;
        public Task<AuthenticodeVerificationResult> VerifyAsync(string filePath, string? expectedThumbprint = null,
            CancellationToken ct = default)
            => Task.FromResult(new AuthenticodeVerificationResult(_status, "Fake", new string('A', 40), null));
    }
}
