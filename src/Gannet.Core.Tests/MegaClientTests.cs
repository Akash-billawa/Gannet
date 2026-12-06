using System.Buffers.Binary;
using System.IO.Compression;
using System.Security.Cryptography;
using Gannet.Core.Engine;
using Xunit;

namespace Gannet.Core.Tests;

public sealed class MegaClientTests
{
    [Theory]
    [InlineData("https://mega.nz/file/CbhU2a6R#AAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAA", MegaLinkKind.File, "CbhU2a6R", null, false)]
    [InlineData("https://mega.nz/#!CbhU2a6R!AAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAA", MegaLinkKind.File, "CbhU2a6R", null, false)]
    [InlineData("https://mega.nz/folder/GbgVmQDA#zFhTzK6S8JJOkz86EMMaxA", MegaLinkKind.Folder, "GbgVmQDA", null, false)]
    [InlineData("https://mega.nz/folder/GbgVmQDA?mega_mode=zip#zFhTzK6S8JJOkz86EMMaxA", MegaLinkKind.Folder, "GbgVmQDA", null, true)]
    [InlineData("https://mega.nz/folder/GbgVmQDA#zFhTzK6S8JJOkz86EMMaxA/file/vaIBRKgS", MegaLinkKind.FolderFile, "GbgVmQDA", "vaIBRKgS", false)]
    [InlineData("https://mega.nz/#F!GbgVmQDA!zFhTzK6S8JJOkz86EMMaxA", MegaLinkKind.Folder, "GbgVmQDA", null, false)]
    public void TryParseMegaUrl_ValidFormats_ParsesExpectedParts(
        string url, MegaLinkKind expectedKind, string expectedRootId, string? expectedNodeId, bool expectedZip)
    {
        var ok = MegaClient.TryParseMegaUrl(new Uri(url), out var info);

        Assert.True(ok);
        Assert.Equal(expectedKind, info.Kind);
        Assert.Equal(expectedRootId, info.RootId);
        Assert.Equal(expectedNodeId, info.NodeId);
        Assert.Equal(expectedZip, info.AsZip);
        Assert.True(CloudStorageResolver.IsSupported(new Uri(url), out var provider));
        Assert.Equal(CloudStorageProvider.Mega, provider);
    }

    [Theory]
    [InlineData("https://mega.nz/folder/GbgVmQDA")]
    [InlineData("https://mega.nz/fm/abc")]
    [InlineData("https://mega.nz/file/abc#tooShort")]
    [InlineData("https://example.com/folder/GbgVmQDA#zFhTzK6S8JJOkz86EMMaxA")]
    public void TryParseMegaUrl_MissingKeyOrUnsupported_ReturnsFalse(string url)
    {
        Assert.False(MegaClient.TryParseMegaUrl(new Uri(url), out _));
        Assert.False(CloudStorageResolver.IsSupported(new Uri(url), out _));
    }

    [Fact]
    public void TryParseMegaUrl_SelectedNodesQuery_RoundTripsAndFilters()
    {
        var uri = new Uri("https://mega.nz/folder/GbgVmQDA?mega_mode=zip&mega_sel=vaIBRKgS,7PBDzQyD#zFhTzK6S8JJOkz86EMMaxA");

        Assert.True(MegaClient.TryParseMegaUrl(uri, out var info));
        Assert.True(info.AsZip);
        Assert.Equal(new[] { "vaIBRKgS", "7PBDzQyD" }, info.SelectedNodeIds);
        Assert.Contains("mega_sel=vaIBRKgS,7PBDzQyD", info.CanonicalUrl);
        Assert.Contains("#zFhTzK6S8JJOkz86EMMaxA", info.CanonicalUrl);
    }

    [Fact]
    public void DecryptCtr_SupportsZeroAndUnalignedResumeOffsets()
    {
        var aesKey = Enumerable.Range(0, 16).Select(i => (byte)(i * 7 + 3)).ToArray();
        var nonce8 = Enumerable.Range(10, 8).Select(i => (byte)i).ToArray();
        var plain = Enumerable.Range(0, 5000).Select(i => (byte)(i % 251)).ToArray();

        // Encrypt via MEGA CTR keystream
        var cipher = new byte[plain.Length];
        using (var aes = Aes.Create())
        {
            aes.Key = aesKey;
            var counter = new byte[16];
            nonce8.CopyTo(counter, 0);
            var keystream = new byte[16];
            for (var off = 0; off < plain.Length; off += 16)
            {
                BinaryPrimitives.WriteUInt64BigEndian(counter.AsSpan(8, 8), (ulong)(off / 16));
                aes.EncryptEcb(counter, keystream, PaddingMode.None);
                var len = Math.Min(16, plain.Length - off);
                for (var i = 0; i < len; i++)
                    cipher[off + i] = (byte)(plain[off + i] ^ keystream[i]);
            }

            // Full decrypt from offset 0
            var fullDec = new byte[cipher.Length];
            MegaClient.DecryptCtr(aes, nonce8, 0, cipher, fullDec);
            Assert.Equal(plain, fullDec);

            // Unaligned resume decrypt from offset 1237
            const int resumeOffset = 1237;
            var partialDec = new byte[cipher.Length - resumeOffset];
            MegaClient.DecryptCtr(aes, nonce8, resumeOffset, cipher.AsSpan(resumeOffset), partialDec);
            Assert.Equal(plain.AsSpan(resumeOffset).ToArray(), partialDec);
        }
    }

    [Fact]
    public void TryParseMegaUrl_SingleSelectedNodeWithZipMode_PreservesFolderKindAndZipFlag()
    {
        var uri = new Uri("https://mega.nz/folder/GbgVmQDA?mega_mode=zip&mega_sel=vaIBRKgS#zFhTzK6S8JJOkz86EMMaxA");

        Assert.True(MegaClient.TryParseMegaUrl(uri, out var info));
        Assert.Equal(MegaLinkKind.Folder, info.Kind);
        Assert.True(info.IsFolder);
        Assert.False(info.HasSingleNode);
        Assert.True(info.AsZip);
        Assert.Equal(new[] { "vaIBRKgS" }, info.SelectedNodeIds);
        Assert.Equal("https://mega.nz/folder/GbgVmQDA?mega_mode=zip&mega_sel=vaIBRKgS#zFhTzK6S8JJOkz86EMMaxA", info.CanonicalUrl);
    }

    [Fact]
    public void MegaZipArchive_CreatedLikeDownloadManager_OpensAndPassesValidation()
    {
        var tmpZip = Path.Combine(Path.GetTempPath(), $"gannet-mega-zip-{Guid.NewGuid():N}.zip");
        try
        {
            var payload = "%PDF-1.5\n%test mega decrypted payload\n"u8.ToArray();
            using (var fs = new FileStream(tmpZip, FileMode.Create, FileAccess.Write, FileShare.ReadWrite))
            using (var zip = new ZipArchive(fs, ZipArchiveMode.Create, leaveOpen: true))
            {
                var entry = zip.CreateEntry("sample.pdf", CompressionLevel.Fastest);
                using var es = entry.Open();
                es.Write(payload, 0, payload.Length);
            }

            Assert.True(DownloadResponseValidator.ValidateDownloadedFile(tmpZip, "@CleanLib.zip", null, out var validationError), validationError);

            using var readZip = ZipFile.OpenRead(tmpZip);
            var readEntry = Assert.Single(readZip.Entries);
            Assert.Equal("sample.pdf", readEntry.FullName);
            using var rs = readEntry.Open();
            using var ms = new MemoryStream();
            rs.CopyTo(ms);
            Assert.Equal(payload, ms.ToArray());
        }
        finally
        {
            try { if (File.Exists(tmpZip)) File.Delete(tmpZip); } catch { }
        }
    }
}
