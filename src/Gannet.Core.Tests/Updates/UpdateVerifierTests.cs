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

    private sealed class FakeAuthenticode : IAuthenticodeVerifier
    {
        private readonly AuthenticodeStatus _status;
        public FakeAuthenticode(AuthenticodeStatus status) => _status = status;
        public Task<AuthenticodeVerificationResult> VerifyAsync(string filePath, string? expectedThumbprint = null,
            CancellationToken ct = default)
            => Task.FromResult(new AuthenticodeVerificationResult(_status, "Fake", new string('A', 40), null));
    }
}
