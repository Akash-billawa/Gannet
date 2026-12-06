using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Net.Http;
using System.Threading;
using System.Threading.Tasks;

namespace Gannet.Core.Engine;

/// <summary>
/// Range source that coordinates multi-connection downloads across multiple independent
/// mirrors (HTTP, HTTPS, FTP) with automatic mirror failover and load balancing.
/// Used for Metalink swarm downloads (RFC 5854) and multi-source accelerated downloads.
/// </summary>
public sealed class MultiMirrorFileRangeSource : IFileRangeSource
{
    private readonly HttpClient _http;
    private readonly IReadOnlyList<string> _mirrors;
    private readonly long _totalSize;
    private int _mirrorCursor = -1;
    private readonly ConcurrentDictionary<string, int> _failureCounts = new(StringComparer.OrdinalIgnoreCase);

    public IReadOnlyList<string> Mirrors => _mirrors;

    public MultiMirrorFileRangeSource(HttpClient http, IEnumerable<string> mirrors, long totalSize)
    {
        _http = http;
        _mirrors = mirrors.Where(m => !string.IsNullOrWhiteSpace(m)).Distinct().ToList();
        if (_mirrors.Count == 0)
        {
            throw new ArgumentException("At least one mirror URL must be provided.", nameof(mirrors));
        }
        _totalSize = totalSize;
    }

    public async Task<Stream> OpenAsync(long from, long to, CancellationToken ct)
    {
        var mirrorCount = _mirrors.Count;
        var attempts = 0;
        Exception? lastException = null;
        var startCursor = (Interlocked.Increment(ref _mirrorCursor) & 0x7FFFFFFF) % mirrorCount;

        // Try healthy mirrors in round-robin sequence; if a mirror fails, fail over to the next
        while (attempts < mirrorCount)
        {
            ct.ThrowIfCancellationRequested();
            var index = (startCursor + attempts) % mirrorCount;
            var mirrorUrl = _mirrors[index];

            // If a mirror has repeatedly failed (> 3 errors), deprioritize it unless all have failed
            if (_failureCounts.TryGetValue(mirrorUrl, out var fails) && fails > 3 && attempts < mirrorCount - 1)
            {
                attempts++;
                continue;
            }

            try
            {
                using var request = new HttpRequestMessage(HttpMethod.Get, mirrorUrl);
                request.Headers.TryAddWithoutValidation("Range", $"bytes={from}-{to}");

                var response = await _http.SendAsync(request, HttpCompletionOption.ResponseHeadersRead, ct).ConfigureAwait(false);
                var status = (int)response.StatusCode;

                if (status is not (200 or 206))
                {
                    response.Dispose();
                    RecordFailure(mirrorUrl);
                    throw new HttpRequestException($"Mirror '{mirrorUrl}' returned HTTP {status} for bytes {from}-{to}.");
                }

                if (status == 200 && from != 0)
                {
                    response.Dispose();
                    RecordFailure(mirrorUrl);
                    throw new HttpRequestException($"Mirror '{mirrorUrl}' ignored byte range for segment {from}-{to}.");
                }

                if (!DownloadResponseValidator.ValidateHttpResponse(response, mirrorUrl, out var validationError))
                {
                    response.Dispose();
                    RecordFailure(mirrorUrl);
                    throw new HttpRequestException($"Mirror '{mirrorUrl}' response rejected: {validationError}");
                }

                // Success on this mirror
                _failureCounts.TryRemove(mirrorUrl, out _);
                var body = await response.Content.ReadAsStreamAsync(ct).ConfigureAwait(false);
                return new ResponseOwnedStream(body, response);
            }
            catch (Exception ex) when (ex is not OperationCanceledException)
            {
                lastException = ex;
                RecordFailure(mirrorUrl);
                attempts++;
            }
        }

        throw new HttpRequestException(
            $"All {_mirrors.Count} mirrors failed to satisfy range bytes {from}-{to}. Last error: {lastException?.Message}",
            lastException);
    }

    private void RecordFailure(string mirrorUrl)
    {
        _failureCounts.AddOrUpdate(mirrorUrl, 1, (_, existing) => existing + 1);
    }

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
                try { await _inner.DisposeAsync().ConfigureAwait(false); } catch { }
                _response.Dispose();
            }
            await base.DisposeAsync().ConfigureAwait(false);
        }
    }
}
