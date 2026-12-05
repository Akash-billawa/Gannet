using System.Net;
using System.Text;
using Gannet.Core.Engine;
using Xunit;

namespace Gannet.Core.Tests;

public class TorrentPreviewTests
{
    [Fact]
    public void SingleFileTorrent_ReturnsOneRowAndTotalSize()
    {
        var result = TorrentPreview.Parse(SingleFileTorrent());

        Assert.True(result.Available, result.Error);
        Assert.Equal("sample.bin", result.Name);
        Assert.Equal(1234, result.TotalSize);
        Assert.False(result.MultiFile);
        var file = Assert.Single(result.Files);
        Assert.Equal("sample.bin", file.Path);
        Assert.Equal(1234, file.Length);
        Assert.Equal("http://tracker.example/announce", result.Announce);
        Assert.Equal("fixture comment", result.Comment);
        Assert.Equal("Gannet tests", result.CreatedBy);
        Assert.Equal(DateTimeOffset.FromUnixTimeSeconds(1700000000), result.CreationDate);
    }

    [Fact]
    public void MultiFileTorrent_JoinsPathsAndSumsSizes()
    {
        var result = TorrentPreview.Parse(MultiFileTorrent());

        Assert.True(result.Available, result.Error);
        Assert.Equal("bundle", result.Name);
        Assert.True(result.MultiFile);
        Assert.Equal(30, result.TotalSize);
        Assert.Collection(result.Files,
            first =>
            {
                Assert.Equal("dir/a.txt", first.Path);
                Assert.Equal(10, first.Length);
            },
            second =>
            {
                Assert.Equal("b.bin", second.Path);
                Assert.Equal(20, second.Length);
            });
    }

    [Fact]
    public void OptionalMetadata_IsNullWhenAbsent()
    {
        var torrent = BDict(("info", BDict(
            ("length", Int(0)),
            ("name", Enc("empty.bin")))));

        var result = TorrentPreview.Parse(torrent);

        Assert.True(result.Available, result.Error);
        Assert.Equal(0, result.TotalSize);
        Assert.Single(result.Files);
        Assert.Null(result.Announce);
        Assert.Null(result.Comment);
        Assert.Null(result.CreatedBy);
        Assert.Null(result.CreationDate);
    }

    [Fact]
    public void MalformedTorrents_AreRejectedWithoutThrowing()
    {
        var validInfo = BDict(("length", Int(1)), ("name", Enc("x.bin")));
        var cases = new (string Name, byte[] Data)[]
        {
            ("empty", Array.Empty<byte>()),
            ("non-dictionary root", Int(42)),
            ("list root", BList()),
            ("truncated string", Encoding.ASCII.GetBytes("5:abc")),
            ("truncated integer", Encoding.ASCII.GetBytes("i12")),
            ("unterminated list", Encoding.ASCII.GetBytes("l")),
            ("unterminated dictionary", Encoding.ASCII.GetBytes("d")),
            ("missing info", BDict(("announce", Enc("http://tracker")))),
            ("info not a dictionary", BDict(("info", Int(1)))),
            ("missing name", WithInfo(("length", Int(1)))),
            ("name not a string", WithInfo(("length", Int(1)), ("name", Int(1)))),
            ("missing length", WithInfo(("name", Enc("x.bin")))),
            ("negative length", WithInfo(("length", Int(-1)), ("name", Enc("x.bin")))),
            ("files not a list", WithInfo(("name", Enc("x")), ("files", Int(1)))),
            ("empty files list", WithInfo(("name", Enc("x")), ("files", BList()))),
            ("file entry not a dictionary", WithInfo(("name", Enc("x")), ("files", BList(Int(1))))),
            ("file missing length", WithInfo(("name", Enc("x")),
                ("files", BList(BDict(("path", BList(Enc("a")))))))),
            ("file missing path", WithInfo(("name", Enc("x")),
                ("files", BList(BDict(("length", Int(1))))))),
            ("empty path", WithInfo(("name", Enc("x")),
                ("files", BList(BDict(("length", Int(1)), ("path", BList())))))),
            ("path component not a string", WithInfo(("name", Enc("x")),
                ("files", BList(BDict(("length", Int(1)), ("path", BList(Int(1)))))))),
            ("path traversal", WithInfo(("name", Enc("x")),
                ("files", BList(BDict(("length", Int(1)), ("path", BList(Enc("..")))))))),
            ("path separator", WithInfo(("name", Enc("x")),
                ("files", BList(BDict(("length", Int(1)), ("path", BList(Enc("a/b")))))))),
            ("duplicate info key", WithInfo(
                ("length", Int(1)), ("length", Int(2)), ("name", Enc("x")))),
            ("duplicate root key", BDict(("info", validInfo), ("info", validInfo))),
            ("leading-zero integer", Encoding.ASCII.GetBytes("i01e")),
            ("negative zero", Encoding.ASCII.GetBytes("i-0e")),
            ("trailing bytes", Cat(SingleFileTorrent(), new[] { (byte)'x' })),
            ("excess nesting", Cat(
                Enumerable.Repeat((byte)'l', TorrentPreview.MaxNestingDepth + 2).ToArray(),
                Enumerable.Repeat((byte)'e', TorrentPreview.MaxNestingDepth + 2).ToArray()))
        };

        foreach (var (name, data) in cases)
        {
            var result = TorrentPreview.Parse(data);
            Assert.False(result.Available, name);
            Assert.False(string.IsNullOrWhiteSpace(result.Error), name);
        }
    }

    [Theory]
    [InlineData(true, 1, true)]
    [InlineData(true, 300, true)]
    [InlineData(true, TorrentPreview.MaxTorrentBytes, true)]
    [InlineData(true, 0, false)]
    [InlineData(true, -1, false)]
    [InlineData(true, TorrentPreview.MaxTorrentBytes + 1L, false)]
    [InlineData(false, 300, false)]
    public void PreviewGating_RequiresHttpAndSizeWithinCap(bool httpTarget, long totalSize, bool expected)
    {
        Assert.Equal(expected, TorrentPreview.IsPreviewable(httpTarget, totalSize));
    }

    [Fact]
    public void OversizeInput_IsRejectedBeforeParsing()
    {
        var result = TorrentPreview.Parse(new byte[TorrentPreview.MaxTorrentBytes + 1]);

        Assert.False(result.Available);
        Assert.Contains("too large", result.Error);
    }

    [Fact]
    public void TooManyFiles_IsRejectedWithLimitMessage()
    {
        var files = Enumerable.Range(0, TorrentPreview.MaxFileCount + 1)
            .Select(_ => BDict(("length", Int(0)), ("path", BList(Enc("f")))))
            .ToArray();
        var torrent = BDict(("info", BDict(("files", BList(files)), ("name", Enc("many")))));

        var result = TorrentPreview.Parse(torrent);

        Assert.False(result.Available);
        Assert.Contains("limit", result.Error);
    }

    [Fact]
    public async Task Fetch_RejectsOversizeAdvertisedSizeBeforeRequest()
    {
        using var handler = new StubHandler(_ => new HttpResponseMessage(HttpStatusCode.OK));
        using var http = new HttpClient(handler);

        var result = await TorrentPreview.FetchAsync(http, "http://test/x.torrent",
            TorrentPreview.MaxTorrentBytes + 1);

        Assert.False(result.Available);
        Assert.Contains("too large", result.Error);
        Assert.Equal(0, handler.Calls);
    }

    [Fact]
    public async Task Fetch_MapsHttpFailureToResult()
    {
        using var handler = new StubHandler(_ => new HttpResponseMessage(HttpStatusCode.InternalServerError)
        {
            Content = new StringContent("nope")
        });
        using var http = new HttpClient(handler);

        var result = await TorrentPreview.FetchAsync(http, "http://test/x.torrent", 100);

        Assert.False(result.Available);
        Assert.Contains("500", result.Error);
    }

    [Fact]
    public async Task Fetch_StopsAtTheByteCapWhenContentLengthIsUnknown()
    {
        var body = new byte[TorrentPreview.MaxTorrentBytes + 1];
        var content = new ByteArrayContent(body);
        content.Headers.ContentLength = null;
        using var handler = new StubHandler(_ => new HttpResponseMessage(HttpStatusCode.OK)
        {
            Content = content
        });
        using var http = new HttpClient(handler);

        var result = await TorrentPreview.FetchAsync(http, "http://test/x.torrent", 1);

        Assert.False(result.Available);
        Assert.Contains("preview limit", result.Error);
    }

    [Fact]
    public async Task Fetch_ReturnsTheSameMetadataAsParse()
    {
        var body = MultiFileTorrent();
        using var handler = new StubHandler(_ => new HttpResponseMessage(HttpStatusCode.OK)
        {
            Content = new ByteArrayContent(body)
        });
        using var http = new HttpClient(handler);

        var fetched = await TorrentPreview.FetchAsync(http, "http://test/x.torrent", body.Length);
        var parsed = TorrentPreview.Parse(body);

        Assert.True(fetched.Available, fetched.Error);
        Assert.Equal(parsed.Name, fetched.Name);
        Assert.Equal(parsed.TotalSize, fetched.TotalSize);
        Assert.Equal(parsed.Files.Count, fetched.Files.Count);
        Assert.Equal(parsed.Files.Select(f => f.Path), fetched.Files.Select(f => f.Path));
        Assert.Equal(parsed.Files.Select(f => f.Length), fetched.Files.Select(f => f.Length));
    }

    private sealed class StubHandler(Func<HttpRequestMessage, HttpResponseMessage> respond)
        : HttpMessageHandler
    {
        public int Calls { get; private set; }

        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request,
            CancellationToken cancellationToken)
        {
            Calls++;
            return Task.FromResult(respond(request));
        }
    }

    private static byte[] SingleFileTorrent() => BDict(
        ("announce", Enc("http://tracker.example/announce")),
        ("comment", Enc("fixture comment")),
        ("created by", Enc("Gannet tests")),
        ("creation date", Int(1700000000)),
        ("info", BDict(
            ("length", Int(1234)),
            ("name", Enc("sample.bin")),
            ("piece length", Int(16384)),
            ("pieces", Enc("01234567890123456789")))));

    private static byte[] MultiFileTorrent() => BDict(
        ("info", BDict(
            ("files", BList(
                BDict(("length", Int(10)), ("path", BList(Enc("dir"), Enc("a.txt")))),
                BDict(("length", Int(20)), ("path", BList(Enc("b.bin")))))),
            ("name", Enc("bundle")),
            ("piece length", Int(16384)),
            ("pieces", Enc("01234567890123456789")))));

    private static byte[] Enc(string value)
    {
        var bytes = Encoding.UTF8.GetBytes(value);
        return Cat(Encoding.ASCII.GetBytes($"{bytes.Length}:"), bytes);
    }

    private static byte[] Int(long value) => Encoding.ASCII.GetBytes($"i{value}e");

    private static byte[] WithInfo(params (string Key, byte[] Value)[] entries) =>
        BDict(("info", BDict(entries)));

    private static byte[] BDict(params (string Key, byte[] Value)[] entries)
    {
        var parts = new List<byte[]> { new[] { (byte)'d' } };
        foreach (var (key, value) in entries)
        {
            parts.Add(Enc(key));
            parts.Add(value);
        }
        parts.Add(new[] { (byte)'e' });
        return Cat(parts.ToArray());
    }

    private static byte[] BList(params byte[][] items) => Cat(
        new[] { new[] { (byte)'l' } }
            .Concat(items)
            .Append(new[] { (byte)'e' })
            .ToArray());

    private static byte[] Cat(params byte[][] parts)
    {
        var result = new byte[parts.Sum(p => p.Length)];
        var offset = 0;
        foreach (var part in parts)
        {
            Buffer.BlockCopy(part, 0, result, offset, part.Length);
            offset += part.Length;
        }
        return result;
    }
}
