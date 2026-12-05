using System.Text;
using Gannet.Core.QrTransfer;

namespace Gannet.Core.Tests.QrTransfer;

public sealed class QrTransferReassemblerTests
{
    private static (string Payload, QrTransferBuildResult Built) BuildMultiPartTransfer(
        int itemCount = 12,
        bool useGzip = true,
        string? passphrase = null,
        int targetPayloadBytesPerPart = 64,
        int pbkdf2Iterations = 10_000)
    {
        var sb = new StringBuilder();
        sb.Append("{\"items\":[");
        for (int i = 0; i < itemCount; i++)
        {
            if (i > 0) sb.Append(',');
            sb.Append($"{{\"id\":{i},\"token\":\"{Guid.NewGuid():N}\"}}");
        }
        sb.Append("]}");

        string payload = sb.ToString();
        QrTransferBuildResult built = QrTransferProtocol.Build(payload, new QrTransferOptions
        {
            TargetPayloadBytesPerPart = targetPayloadBytesPerPart,
            UseGzip = useGzip,
            Passphrase = passphrase,
            Pbkdf2Iterations = pbkdf2Iterations
        });

        Assert.True(built.PartCount >= 4, $"Expected at least 4 parts, got {built.PartCount}.");
        return (payload, built);
    }

    [Fact]
    public void SequentialParts_CompleteAndReconstructExactly()
    {
        (string payload, QrTransferBuildResult built) = BuildMultiPartTransfer();
        var reassembler = new QrTransferReassembler();

        for (int i = 0; i < built.Envelopes.Count; i++)
        {
            QrAcceptResult accept = reassembler.Accept(built.Envelopes[i]);
            Assert.True(accept.Accepted);
            Assert.False(accept.Duplicate);
            Assert.NotNull(accept.Session);
            Assert.Equal(i + 1, accept.Session!.ReceivedCount);
            Assert.Equal(i == built.PartCount - 1, accept.Completed);
        }

        QrTransferReconstructionResult completed = reassembler.TryComplete(built.TransferId);
        Assert.True(completed.Success);
        Assert.Equal(payload, completed.PayloadJson);
        Assert.Null(reassembler.GetSession(built.TransferId));
    }

    [Fact]
    public void RandomOrderParts_CompleteAndReconstructExactly()
    {
        (string payload, QrTransferBuildResult built) = BuildMultiPartTransfer(itemCount: 8, useGzip: false);
        var reassembler = new QrTransferReassembler();

        var order = new List<int> { 2, 0, 3, 1 };
        for (int i = 4; i < built.PartCount; i++)
        {
            order.Add(i);
        }

        for (int step = 0; step < order.Count; step++)
        {
            QrAcceptResult accept = reassembler.Accept(built.Envelopes[order[step]]);
            Assert.True(accept.Accepted);
            Assert.False(accept.Duplicate);
            Assert.Equal(step == order.Count - 1, accept.Completed);
        }

        QrTransferReconstructionResult completed = reassembler.TryComplete(built.TransferId);
        Assert.True(completed.Success);
        Assert.Equal(payload, completed.PayloadJson);
    }

    [Fact]
    public void DuplicatePart_IsAcknowledged_AndDoesNotChangeProgress()
    {
        (_, QrTransferBuildResult built) = BuildMultiPartTransfer();
        var reassembler = new QrTransferReassembler();

        QrAcceptResult first = reassembler.Accept(built.Envelopes[0]);
        Assert.True(first.Accepted);
        Assert.False(first.Duplicate);
        Assert.Equal(1, first.Session!.ReceivedCount);

        QrAcceptResult dup = reassembler.Accept(built.Envelopes[0]);
        Assert.True(dup.Accepted);
        Assert.True(dup.Duplicate);
        Assert.False(dup.Completed);
        Assert.NotNull(dup.Session);
        Assert.Equal(1, dup.Session!.ReceivedCount);
        Assert.Equal(new[] { 0 }, dup.Session.ReceivedIndexes);
    }

    [Fact]
    public void ConflictingPartSameIndex_IsRejected()
    {
        (_, QrTransferBuildResult built) = BuildMultiPartTransfer(useGzip: false);
        var reassembler = new QrTransferReassembler();

        QrAcceptResult first = reassembler.Accept(built.Envelopes[0]);
        Assert.True(first.Accepted);

        QrTransferEnvelope original0 = QrTransferProtocol.Parse(built.Envelopes[0]).Envelope!;
        byte[] originalBytes = QrTransferProtocol.TryBase64UrlDecode(original0.PayloadPart, out byte[] decoded)
            ? decoded
            : throw new InvalidOperationException();

        byte[] conflictingBytes = (byte[])originalBytes.Clone();
        conflictingBytes[0] ^= 0x01;

        string conflictingJson = QrTransferProtocol.Serialize(original0 with
        {
            PayloadPart = QrTransferProtocol.Base64UrlEncode(conflictingBytes)
        });

        QrAcceptResult rejected = reassembler.Accept(conflictingJson);
        Assert.False(rejected.Accepted);
        Assert.False(rejected.Duplicate);
        Assert.Equal("ERR_CONFLICTING_PART", rejected.ErrorCode);
        Assert.Equal(1, reassembler.GetSession(built.TransferId)!.ReceivedCount);
    }

    [Fact]
    public void MissingPart_TryCompleteFailsIncomplete_AndNeverReturnsPartialPayload()
    {
        (_, QrTransferBuildResult built) = BuildMultiPartTransfer();
        var reassembler = new QrTransferReassembler();

        for (int i = 0; i < built.PartCount - 1; i++)
        {
            Assert.True(reassembler.Accept(built.Envelopes[i]).Accepted);
        }

        QrTransferReconstructionResult incomplete = reassembler.TryComplete(built.TransferId);
        Assert.False(incomplete.Success);
        Assert.Equal("ERR_INCOMPLETE_TRANSFER", incomplete.ErrorCode);
        Assert.Null(incomplete.PayloadJson);
        Assert.NotNull(reassembler.GetSession(built.TransferId));
    }

    [Fact]
    public void TamperedPart_CompletesButReconstructionFailsChecksum()
    {
        (_, QrTransferBuildResult built) = BuildMultiPartTransfer(useGzip: false);
        var reassembler = new QrTransferReassembler();

        for (int i = 0; i < built.PartCount - 1; i++)
        {
            Assert.True(reassembler.Accept(built.Envelopes[i]).Accepted);
        }

        QrTransferEnvelope last = QrTransferProtocol.Parse(built.Envelopes[^1]).Envelope!;
        Assert.True(QrTransferProtocol.TryBase64UrlDecode(last.PayloadPart, out byte[] lastBytes));
        lastBytes[0] = lastBytes[0] == (byte)'A' ? (byte)'B' : (byte)'A';

        string tamperedLastJson = QrTransferProtocol.Serialize(last with
        {
            PayloadPart = QrTransferProtocol.Base64UrlEncode(lastBytes)
        });

        QrAcceptResult lastAccept = reassembler.Accept(tamperedLastJson);
        Assert.True(lastAccept.Accepted);
        Assert.True(lastAccept.Completed);

        QrTransferReconstructionResult failed = reassembler.TryComplete(built.TransferId);
        Assert.False(failed.Success);
        Assert.Equal("ERR_CHECKSUM_MISMATCH", failed.ErrorCode);
        Assert.Null(failed.PayloadJson);
    }

    [Fact]
    public void DifferentTransferIds_CreateIsolatedSessions()
    {
        (string payloadA, QrTransferBuildResult builtA) = BuildMultiPartTransfer(itemCount: 10);
        (_, QrTransferBuildResult builtB) = BuildMultiPartTransfer(itemCount: 10);
        var reassembler = new QrTransferReassembler();

        Assert.True(reassembler.Accept(builtB.Envelopes[0]).Accepted);

        foreach (string env in builtA.Envelopes)
        {
            Assert.True(reassembler.Accept(env).Accepted);
        }

        Assert.Equal(2, reassembler.Sessions.Count);
        Assert.Equal(1, reassembler.GetSession(builtB.TransferId)!.ReceivedCount);

        QrTransferReconstructionResult completedA = reassembler.TryComplete(builtA.TransferId);
        Assert.True(completedA.Success);
        Assert.Equal(payloadA, completedA.PayloadJson);

        QrTransferSessionSnapshot? remainingB = reassembler.GetSession(builtB.TransferId);
        Assert.NotNull(remainingB);
        Assert.Equal(1, remainingB!.ReceivedCount);

        QrTransferReconstructionResult failedB = reassembler.TryComplete(builtB.TransferId);
        Assert.False(failedB.Success);
        Assert.Equal("ERR_INCOMPLETE_TRANSFER", failedB.ErrorCode);
    }

    [Fact]
    public void MetadataMismatchSameId_IsRejected()
    {
        (_, QrTransferBuildResult built) = BuildMultiPartTransfer();
        var reassembler = new QrTransferReassembler();

        Assert.True(reassembler.Accept(built.Envelopes[0]).Accepted);

        QrTransferEnvelope part1 = QrTransferProtocol.Parse(built.Envelopes[1]).Envelope!;
        string alteredSha = (part1.PayloadSha256[0] == 'a' ? 'b' : 'a') + part1.PayloadSha256[1..];
        string mismatchedShaJson = QrTransferProtocol.Serialize(part1 with { PayloadSha256 = alteredSha });

        QrAcceptResult shaMismatch = reassembler.Accept(mismatchedShaJson);
        Assert.False(shaMismatch.Accepted);
        Assert.Equal("ERR_METADATA_MISMATCH", shaMismatch.ErrorCode);

        string mismatchedPartCountJson = QrTransferProtocol.Serialize(part1 with { PartCount = part1.PartCount + 1 });
        QrAcceptResult countMismatch = reassembler.Accept(mismatchedPartCountJson);
        Assert.False(countMismatch.Accepted);
        Assert.Equal("ERR_METADATA_MISMATCH", countMismatch.ErrorCode);

        QrTransferSessionSnapshot snapshot = reassembler.GetSession(built.TransferId)!;
        Assert.Equal(1, snapshot.ReceivedCount);
        Assert.Equal(built.PayloadSha256, snapshot.PayloadSha256);
        Assert.Equal(built.PartCount, snapshot.PartCount);
    }

    [Fact]
    public void InvalidEnvelope_IsRejectedWithoutCreatingSession()
    {
        var reassembler = new QrTransferReassembler();

        QrAcceptResult emptyResult = reassembler.Accept("");
        Assert.False(emptyResult.Accepted);
        Assert.Equal("ERR_EMPTY_ENVELOPE", emptyResult.ErrorCode);
        Assert.Null(emptyResult.Session);

        QrAcceptResult malformedResult = reassembler.Accept("{not-valid-json");
        Assert.False(malformedResult.Accepted);
        Assert.Equal("ERR_INVALID_JSON", malformedResult.ErrorCode);
        Assert.Null(malformedResult.Session);

        Assert.Empty(reassembler.Sessions);
    }

    [Fact]
    public void SessionCap_Enforced()
    {
        (_, QrTransferBuildResult t1) = BuildMultiPartTransfer();
        (_, QrTransferBuildResult t2) = BuildMultiPartTransfer();
        (_, QrTransferBuildResult t3) = BuildMultiPartTransfer();

        var reassembler = new QrTransferReassembler(maxConcurrentSessions: 2);

        Assert.True(reassembler.Accept(t1.Envelopes[0]).Accepted);
        Assert.True(reassembler.Accept(t2.Envelopes[0]).Accepted);

        QrAcceptResult capped = reassembler.Accept(t3.Envelopes[0]);
        Assert.False(capped.Accepted);
        Assert.Equal("ERR_TOO_MANY_SESSIONS", capped.ErrorCode);
        Assert.Equal(2, reassembler.Sessions.Count);
    }

    [Fact]
    public void BufferLimit_Enforced()
    {
        // Uncompressed > 4096 bytes so it exceeds the clamped minimum maxBufferedBytes (4096).
        (_, QrTransferBuildResult built) = BuildMultiPartTransfer(
            itemCount: 120,
            useGzip: false,
            targetPayloadBytesPerPart: 400);

        var reassembler = new QrTransferReassembler(maxConcurrentSessions: 4, maxBufferedBytes: 512);

        bool rejectedByLimit = false;
        foreach (string env in built.Envelopes)
        {
            QrAcceptResult res = reassembler.Accept(env);
            if (!res.Accepted)
            {
                Assert.Equal("ERR_BUFFER_LIMIT", res.ErrorCode);
                rejectedByLimit = true;
                break;
            }
        }

        Assert.True(rejectedByLimit, "Expected ERR_BUFFER_LIMIT to be enforced.");
    }

    [Fact]
    public void Remove_And_Clear_Work()
    {
        (_, QrTransferBuildResult t1) = BuildMultiPartTransfer();
        (_, QrTransferBuildResult t2) = BuildMultiPartTransfer();
        var reassembler = new QrTransferReassembler();

        Assert.True(reassembler.Accept(t1.Envelopes[0]).Accepted);
        Assert.True(reassembler.Accept(t2.Envelopes[0]).Accepted);
        Assert.Equal(2, reassembler.Sessions.Count);

        Assert.True(reassembler.Remove(t1.TransferId));
        Assert.False(reassembler.Remove(t1.TransferId));
        Assert.Null(reassembler.GetSession(t1.TransferId));
        Assert.Single(reassembler.Sessions);

        reassembler.Clear();
        Assert.Empty(reassembler.Sessions);
        Assert.Null(reassembler.GetSession(t2.TransferId));
    }

    [Fact]
    public void EncryptedTransfer_WrongPassphraseFails_CorrectPassphraseSucceeds_AndSessionSurvivesFailure()
    {
        const string passphrase = "test-only-reassembler-passphrase";
        (string payload, QrTransferBuildResult built) = BuildMultiPartTransfer(
            itemCount: 10,
            useGzip: true,
            passphrase: passphrase,
            pbkdf2Iterations: 10_000);

        var reassembler = new QrTransferReassembler();
        foreach (string env in built.Envelopes)
        {
            Assert.True(reassembler.Accept(env).Accepted);
        }

        QrTransferReconstructionResult wrongPass = reassembler.TryComplete(built.TransferId, "wrong-passphrase");
        Assert.False(wrongPass.Success);
        Assert.Equal("ERR_DECRYPTION_FAILED", wrongPass.ErrorCode);
        Assert.Null(wrongPass.PayloadJson);

        QrTransferSessionSnapshot? surviving = reassembler.GetSession(built.TransferId);
        Assert.NotNull(surviving);
        Assert.True(surviving!.IsComplete);

        QrTransferReconstructionResult rightPass = reassembler.TryComplete(built.TransferId, passphrase);
        Assert.True(rightPass.Success);
        Assert.Equal(payload, rightPass.PayloadJson);
        Assert.Null(reassembler.GetSession(built.TransferId));
    }

    [Fact]
    public void SessionsSnapshot_ReportsMissingIndexesCorrectly()
    {
        (_, QrTransferBuildResult built) = BuildMultiPartTransfer(itemCount: 8, useGzip: false);
        var reassembler = new QrTransferReassembler();

        Assert.True(reassembler.Accept(built.Envelopes[1]).Accepted);
        Assert.True(reassembler.Accept(built.Envelopes[3]).Accepted);

        QrTransferSessionSnapshot snapshot = reassembler.GetSession(built.TransferId)!;
        Assert.Equal(built.PartCount, snapshot.PartCount);
        Assert.Equal(2, snapshot.ReceivedCount);
        Assert.False(snapshot.IsComplete);
        Assert.Equal(new[] { 1, 3 }, snapshot.ReceivedIndexes);

        int[] expectedMissing = Enumerable.Range(0, built.PartCount).Where(i => i is not (1 or 3)).ToArray();
        Assert.Equal(expectedMissing, snapshot.MissingIndexes);

        IReadOnlyList<QrTransferSessionSnapshot> all = reassembler.Sessions;
        Assert.Single(all);
        Assert.Equal(expectedMissing, all[0].MissingIndexes);
    }
}
