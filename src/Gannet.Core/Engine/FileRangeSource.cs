namespace Gannet.Core.Engine;

/// <summary>
/// Opens an inclusive byte range of a remote file. Implementations exist per
/// protocol so the segmented downloader does not depend on HTTP semantics.
/// </summary>
public interface IFileRangeSource
{
    Task<Stream> OpenAsync(long from, long to, CancellationToken ct);
}

/// <summary>HTTP(S) range reader. Preserves the engine's original validation rules.</summary>
public sealed class HttpFileRangeSource : IFileRangeSource
{
    private readonly HttpClient _http;
    private readonly string _url;
    private readonly long _totalSize;

    public HttpFileRangeSource(HttpClient http, string url, long totalSize)
    {
        _http = http;
        _url = url;
        _totalSize = totalSize;
    }

    public async Task<Stream> OpenAsync(long from, long to, CancellationToken ct)
    {
        using var request = new HttpRequestMessage(HttpMethod.Get, _url);
        request.Headers.TryAddWithoutValidation("Range", $"bytes={from}-{to}");
        var response = await _http.SendAsync(request, HttpCompletionOption.ResponseHeadersRead, ct);
        var status = (int)response.StatusCode;
        if (status is not (200 or 206))
        {
            response.Dispose();
            throw new HttpRequestException($"HTTP {status} for bytes {from}-{to}");
        }
        if (!DownloadResponseValidator.ValidateHttpResponse(response, _url, out var rangeError))
        {
            response.Dispose();
            throw new HttpRequestException(rangeError ?? $"Invalid response for bytes {from}-{to}");
        }
        if (status == 200 && from != 0)
        {
            response.Dispose();
            throw new HttpRequestException("Server ignored Range for the requested segment");
        }
        if (status == 206
            && response.Content.Headers.ContentRange is { HasLength: true, Length: long crTotal }
            && _totalSize > 0
            && crTotal != _totalSize)
        {
            response.Dispose();
            throw new HttpRequestException($"Content-Range total {crTotal} != {_totalSize}");
        }

        var body = await response.Content.ReadAsStreamAsync(ct);
        return new ResponseOwnedStream(body, response);
    }

    /// <summary>Keeps the HttpResponseMessage alive for the lifetime of the body stream.</summary>
    private sealed class ResponseOwnedStream : Stream
    {
        private readonly Stream _inner;
        private readonly HttpResponseMessage _response;
        private bool _disposed;

        public ResponseOwnedStream(Stream inner, HttpResponseMessage response)
        {
            _inner = inner;
            _response = response;
        }

        public override bool CanRead => true;
        public override bool CanSeek => false;
        public override bool CanWrite => false;
        public override long Length => throw new NotSupportedException();
        public override long Position
        {
            get => throw new NotSupportedException();
            set => throw new NotSupportedException();
        }

        public override int Read(byte[] buffer, int offset, int count) => _inner.Read(buffer, offset, count);
        public override Task<int> ReadAsync(byte[] buffer, int offset, int count, CancellationToken ct)
            => _inner.ReadAsync(buffer, offset, count, ct);
        public override ValueTask<int> ReadAsync(Memory<byte> buffer, CancellationToken ct = default)
            => _inner.ReadAsync(buffer, ct);
        public override void Flush() { }
        public override long Seek(long offset, SeekOrigin origin) => throw new NotSupportedException();
        public override void SetLength(long value) => throw new NotSupportedException();
        public override void Write(byte[] buffer, int offset, int count) => throw new NotSupportedException();

        protected override void Dispose(bool disposing)
        {
            if (disposing && !_disposed)
            {
                _disposed = true;
                try { _inner.Dispose(); } catch { }
                _response.Dispose();
            }
            base.Dispose(disposing);
        }

        public override async ValueTask DisposeAsync()
        {
            if (!_disposed)
            {
                _disposed = true;
                try { await _inner.DisposeAsync(); } catch { }
                _response.Dispose();
            }
            await base.DisposeAsync();
        }
    }
}
