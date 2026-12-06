using System.Security.Cryptography;
using System.Text;
using Gannet.Core.Engine;
using Gannet.Core.Security;

namespace Gannet.Core.Tests.EngineTests;

public sealed class IntegrityVerifierCompletedFileTests
{
    [Fact]
    public async Task CompletedFile_PublishesWithMotwAndRemovesStaging()
    {
        if (!OperatingSystem.IsWindows()) return;
        var root = NewRoot();
        try
        {
            var staged = Path.Combine(root, "completed.bin.rdmpart");
            var final = Path.Combine(root, "completed.bin");
            var payload = Encoding.UTF8.GetBytes("completed payload");
            await File.WriteAllBytesAsync(staged, payload);

            var result = await NewVerifier().FinalizeCompletedFileAsync(root, staged, final, payload.Length,
                sourceUrl: new Uri("https://example.org/file.bin"));

            Assert.True(result.Succeeded, result.Reason);
            Assert.Equal(final, result.FinalFilePath);
            Assert.False(File.Exists(staged));
            Assert.Equal(payload, await File.ReadAllBytesAsync(final));
            Assert.Equal(3, await new MotwWriter().ReadZoneIdAsync(final));
        }
        finally { Delete(root); }
    }

    [Fact]
    public async Task MotwFailure_LeavesStagingAndNeverPublishes()
    {
        var root = NewRoot();
        try
        {
            var staged = Path.Combine(root, "completed.bin.rdmpart");
            var final = Path.Combine(root, "completed.bin");
            await File.WriteAllTextAsync(staged, "payload");
            var verifier = new IntegrityVerifier(new SafeFileGuard(), new FailedMotwWriter());

            var result = await verifier.FinalizeCompletedFileAsync(root, staged, final, 7);

            Assert.False(result.Succeeded);
            Assert.Equal("ERR_MOTW_WRITE_FAILED", result.ErrorCode);
            Assert.True(File.Exists(staged));
            Assert.False(File.Exists(final));
        }
        finally { Delete(root); }
    }

    [Fact]
    public async Task MotwIsWrittenWhileFinalPathDoesNotExist()
    {
        var root = NewRoot();
        try
        {
            var staged = Path.Combine(root, "completed.bin.rdmpart");
            var final = Path.Combine(root, "completed.bin");
            await File.WriteAllTextAsync(staged, "payload");
            var writer = new RecordingMotwWriter(final);
            var verifier = new IntegrityVerifier(new SafeFileGuard(), writer);

            var result = await verifier.FinalizeCompletedFileAsync(root, staged, final, 7);

            Assert.True(result.Succeeded, result.Reason);
            Assert.True(writer.SawStagedFile);
            Assert.False(writer.FinalExistedDuringWrite);
        }
        finally { Delete(root); }
    }

    [Fact]
    public async Task HashMismatch_LeavesStagingAndNeverPublishes()
    {
        var root = NewRoot();
        try
        {
            var staged = Path.Combine(root, "completed.bin.rdmpart");
            var final = Path.Combine(root, "completed.bin");
            await File.WriteAllTextAsync(staged, "payload");
            var expected = Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes("different"))).ToLowerInvariant();

            var result = await NewVerifier().FinalizeCompletedFileAsync(root, staged, final, 7,
                new IntegrityExpectation(HashAlgorithmKind.Sha256, expected));

            Assert.False(result.Succeeded);
            Assert.Equal("ERR_HASH_MISMATCH", result.ErrorCode);
            Assert.True(File.Exists(staged));
            Assert.False(File.Exists(final));
        }
        finally { Delete(root); }
    }

    [Fact]
    public async Task LengthMismatch_FailsWithoutPublishing()
    {
        var root = NewRoot();
        try
        {
            var staged = Path.Combine(root, "completed.bin.rdmpart");
            var final = Path.Combine(root, "completed.bin");
            await File.WriteAllTextAsync(staged, "payload");

            var result = await NewVerifier().FinalizeCompletedFileAsync(root, staged, final, 8);

            Assert.False(result.Succeeded);
            Assert.Equal("ERR_CORRUPT_SEGMENTS", result.ErrorCode);
            Assert.True(File.Exists(staged));
            Assert.False(File.Exists(final));
        }
        finally { Delete(root); }
    }

    [Fact]
    public async Task ExistingDestination_AutoRenamesAndKeepsMotw()
    {
        if (!OperatingSystem.IsWindows()) return;
        var root = NewRoot();
        try
        {
            var staged = Path.Combine(root, "completed.bin.rdmpart");
            var final = Path.Combine(root, "completed.bin");
            await File.WriteAllTextAsync(staged, "payload");
            await File.WriteAllTextAsync(final, "old");

            var result = await NewVerifier().FinalizeCompletedFileAsync(root, staged, final, 7);

            Assert.True(result.Succeeded, result.Reason);
            Assert.Equal(Path.Combine(root, "completed (1).bin"), result.FinalFilePath);
            Assert.Equal("old", await File.ReadAllTextAsync(final));
            Assert.Equal(3, await new MotwWriter().ReadZoneIdAsync(result.FinalFilePath!));
        }
        finally { Delete(root); }
    }

    [Fact]
    public async Task CompletedFile_TwoRoots_OverwritesWithMotwAndRemovesStaging()
    {
        if (!OperatingSystem.IsWindows()) return;
        var sourceRoot = NewRoot();
        var destinationRoot = NewRoot();
        try
        {
            var staged = Path.Combine(sourceRoot, "media.mp4.rdmpart");
            var final = Path.Combine(destinationRoot, "media.mp4");
            await File.WriteAllTextAsync(staged, "new media");
            await File.WriteAllTextAsync(final, "old media");

            var result = await NewVerifier().FinalizeCompletedFileAsync(
                sourceRoot, destinationRoot, staged, final, 9,
                sourceUrl: new Uri("https://example.org/manifest.mpd"),
                collisionPolicy: DestinationCollisionPolicy.Overwrite);

            Assert.True(result.Succeeded, result.Reason);
            Assert.Equal("new media", await File.ReadAllTextAsync(final));
            Assert.False(File.Exists(staged));
            Assert.Equal(3, await new MotwWriter().ReadZoneIdAsync(final));
        }
        finally { Delete(sourceRoot); Delete(destinationRoot); }
    }

    [Fact]
    public async Task CompletedFile_TwoRoots_MotwFailurePreservesStagingAndDestination()
    {
        var sourceRoot = NewRoot();
        var destinationRoot = NewRoot();
        try
        {
            var staged = Path.Combine(sourceRoot, "media.mp4.rdmpart");
            var final = Path.Combine(destinationRoot, "media.mp4");
            await File.WriteAllTextAsync(staged, "new media");
            await File.WriteAllTextAsync(final, "old media");
            var verifier = new IntegrityVerifier(new SafeFileGuard(), new FailedMotwWriter());

            var result = await verifier.FinalizeCompletedFileAsync(
                sourceRoot, destinationRoot, staged, final, 9,
                collisionPolicy: DestinationCollisionPolicy.Overwrite);

            Assert.False(result.Succeeded);
            Assert.Equal("ERR_MOTW_WRITE_FAILED", result.ErrorCode);
            Assert.Equal("new media", await File.ReadAllTextAsync(staged));
            Assert.Equal("old media", await File.ReadAllTextAsync(final));
        }
        finally { Delete(sourceRoot); Delete(destinationRoot); }
    }

    [Fact]
    public async Task CompletedFile_FailIfExistsPreservesDestinationAndStaging()
    {
        var root = NewRoot();
        try
        {
            var staged = Path.Combine(root, "completed.bin.rdmpart");
            var final = Path.Combine(root, "completed.bin");
            await File.WriteAllTextAsync(staged, "new");
            await File.WriteAllTextAsync(final, "old");

            await Assert.ThrowsAsync<IOException>(() => NewVerifier().FinalizeCompletedFileAsync(
                root, staged, final, 3, collisionPolicy: DestinationCollisionPolicy.FailIfExists));

            Assert.Equal("new", await File.ReadAllTextAsync(staged));
            Assert.Equal("old", await File.ReadAllTextAsync(final));
        }
        finally { Delete(root); }
    }

    [Fact]
    public async Task CompletedFile_PreCancelledTokenLeavesStagingAndNoFinal()
    {
        var root = NewRoot();
        try
        {
            var staged = Path.Combine(root, "completed.bin.rdmpart");
            var final = Path.Combine(root, "completed.bin");
            await File.WriteAllTextAsync(staged, "payload");
            using var cts = new CancellationTokenSource();
            cts.Cancel();

            await Assert.ThrowsAsync<OperationCanceledException>(() => NewVerifier().FinalizeCompletedFileAsync(
                root, staged, final, 7, ct: cts.Token));

            Assert.True(File.Exists(staged));
            Assert.False(File.Exists(final));
        }
        finally { Delete(root); }
    }

    private static IntegrityVerifier NewVerifier() => new(new SafeFileGuard(), new MotwWriter());
    private static string NewRoot()
    {
        var root = Path.Combine(Path.GetTempPath(), "gannet-completed-final-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(root);
        return root;
    }
    private static void Delete(string root) { try { Directory.Delete(root, true); } catch { } }

    private sealed class FailedMotwWriter : IMotwWriter
    {
        public Task<MotwWriteResult> WriteInternetZoneAsync(string filePath, Uri? hostUrl = null,
            Uri? referrerUrl = null, CancellationToken ct = default)
            => Task.FromResult(new MotwWriteResult(MotwWriteStatus.Failed, "denied"));
        public Task<int?> ReadZoneIdAsync(string filePath, CancellationToken ct = default) => Task.FromResult<int?>(null);
    }

    private sealed class RecordingMotwWriter(string finalPath) : IMotwWriter
    {
        public bool SawStagedFile { get; private set; }
        public bool FinalExistedDuringWrite { get; private set; }
        public Task<MotwWriteResult> WriteInternetZoneAsync(string filePath, Uri? hostUrl = null,
            Uri? referrerUrl = null, CancellationToken ct = default)
        {
            SawStagedFile = File.Exists(filePath);
            FinalExistedDuringWrite = File.Exists(finalPath);
            return Task.FromResult(new MotwWriteResult(MotwWriteStatus.Written, null));
        }
        public Task<int?> ReadZoneIdAsync(string filePath, CancellationToken ct = default) => Task.FromResult<int?>(3);
    }
}
