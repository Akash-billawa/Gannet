using System.Security.Cryptography;
using System.Text;
using Gannet.Core.Engine;
using Gannet.Core.Security;
using Xunit;

namespace Gannet.Core.Tests.EngineTests;

public class IntegrityVerifierAndFinalizerTests
{
    private static string NewRoot()
    {
        var root = Path.Combine(Path.GetTempPath(), "gannet-wp21-final-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(root);
        return root;
    }

    private static IntegrityVerifier NewVerifier() => new(new SafeFileGuard(), new MotwWriter());

    private static IReadOnlyList<SegmentSnapshot> FullCoverage(long length)
        => new[] { new SegmentSnapshot(0, 0, length - 1, length) };

    [Theory]
    [InlineData(HashAlgorithmKind.Sha256, 64)]
    [InlineData(HashAlgorithmKind.Sha512, 128)]
    [InlineData(HashAlgorithmKind.Md5, 32)]
    public async Task HashVerificationAndAtomicRename_WithMotwBeforeRename(HashAlgorithmKind kind, int hexLength)
    {
        if (!OperatingSystem.IsWindows()) return;
        var root = NewRoot();
        try
        {
            var payload = Encoding.UTF8.GetBytes("Gannet WP-2.1 integrity payload");
            var part = Path.Combine(root, "sample.rdmpart");
            var final = Path.Combine(root, "sample.bin");
            await File.WriteAllBytesAsync(part, payload);
            var bytes = kind switch
            {
                HashAlgorithmKind.Sha512 => SHA512.HashData(payload),
                HashAlgorithmKind.Md5 => MD5.HashData(payload),
                _ => SHA256.HashData(payload)
            };
            var expected = Convert.ToHexString(bytes).ToLowerInvariant();
            Assert.Equal(hexLength, expected.Length);

            var result = await NewVerifier().FinalizeAsync(root, part, final, payload.Length, FullCoverage(payload.Length),
                new IntegrityExpectation(kind, expected), new Uri("https://example.com/file.bin"));

            Assert.True(result.Succeeded, result.Reason);
            Assert.Equal(expected, result.ComputedHashHex);
            Assert.Equal(MotwWriteStatus.Written, result.MotwStatus);
            Assert.True(File.Exists(final));
            Assert.False(File.Exists(part));
            Assert.Equal(3, await new MotwWriter().ReadZoneIdAsync(final));
        }
        finally { try { Directory.Delete(root, true); } catch { } }
    }

    [Fact]
    public async Task OneByteFlip_TriggersHashMismatch_AndNeverRenames()
    {
        var root = NewRoot();
        try
        {
            var payload = Encoding.UTF8.GetBytes("integrity-check");
            var part = Path.Combine(root, "sample.rdmpart");
            var final = Path.Combine(root, "sample.bin");
            payload[0] ^= 0xFF;
            await File.WriteAllBytesAsync(part, payload);
            var good = Encoding.UTF8.GetBytes("integrity-check");
            var expected = Convert.ToHexString(SHA256.HashData(good)).ToLowerInvariant();

            var result = await NewVerifier().FinalizeAsync(root, part, final, payload.Length, FullCoverage(payload.Length),
                new IntegrityExpectation(HashAlgorithmKind.Sha256, expected));

            Assert.False(result.Succeeded);
            Assert.Equal("ERR_HASH_MISMATCH", result.ErrorCode);
            Assert.False(File.Exists(final));
            Assert.True(File.Exists(part));
        }
        finally { try { Directory.Delete(root, true); } catch { } }
    }

    [Fact]
    public async Task MissingCoverage_TriggersCorruptSegments()
    {
        var root = NewRoot();
        try
        {
            var payload = new byte[16];
            var part = Path.Combine(root, "sample.rdmpart");
            await File.WriteAllBytesAsync(part, payload);
            var result = await NewVerifier().FinalizeAsync(root, part, Path.Combine(root, "out.bin"),
                payload.Length, new[] { new SegmentSnapshot(0, 0, 8, 9) });
            Assert.False(result.Succeeded);
            Assert.Equal("ERR_CORRUPT_SEGMENTS", result.ErrorCode);
        }
        finally { try { Directory.Delete(root, true); } catch { } }
    }

    [Fact]
    public async Task ExistingDestination_AutoRenames()
    {
        if (!OperatingSystem.IsWindows()) return;
        var root = NewRoot();
        try
        {
            var payload = Encoding.UTF8.GetBytes("rename-me");
            var part = Path.Combine(root, "sample.rdmpart");
            var final = Path.Combine(root, "sample.bin");
            await File.WriteAllBytesAsync(part, payload);
            await File.WriteAllTextAsync(final, "old");

            var result = await NewVerifier().FinalizeAsync(root, part, final, payload.Length, FullCoverage(payload.Length));
            Assert.True(result.Succeeded, result.Reason);
            Assert.Equal(Path.Combine(root, "sample (1).bin"), result.FinalFilePath);
            Assert.Equal("old", await File.ReadAllTextAsync(final));
        }
        finally { try { Directory.Delete(root, true); } catch { } }
    }
}
