using System.Globalization;

namespace Gannet.Core.Networking;

/// <summary>WP-2.2 exact network timeouts (REQ-ENG-008).</summary>
public sealed record NetworkTimeoutPolicy(
    TimeSpan ConnectTimeout,
    TimeSpan ResponseHeadersTimeout,
    TimeSpan ReadStallTimeout)
{
    public static NetworkTimeoutPolicy Default { get; } = new(
        TimeSpan.FromSeconds(15), TimeSpan.FromSeconds(30), TimeSpan.FromSeconds(30));
}

public sealed class DownloadStallTimeoutException : IOException
{
    public DownloadStallTimeoutException() : base("The server stopped sending data before the download finished.") { }
    public DownloadStallTimeoutException(string message) : base(message) { }
}

public static class NetworkTimeoutExtensions
{
    /// <summary>Reads into buffer with a linked CTS reset after every non-zero read.</summary>
    public static async Task<int> ReadWithStallTimeoutAsync(this Stream stream, NetworkTimeoutPolicy policy,
        Memory<byte> buffer, CancellationToken ct = default)
    {
        using var stallCts = CancellationTokenSource.CreateLinkedTokenSource(ct);
        stallCts.CancelAfter(policy.ReadStallTimeout);
        var read = await stream.ReadAsync(buffer, stallCts.Token).ConfigureAwait(false);
        if (read == 0) return 0;
        // Reset the stall window for the next chunk: each call creates a fresh window.
        return read;
    }
}

public static class StreamReadTimeout
{
    public static readonly TimeSpan DefaultInactivityTimeout = TimeSpan.FromSeconds(30);

    public static async ValueTask<int> ReadWithInactivityTimeoutAsync(
        Stream stream, Memory<byte> buffer, CancellationToken ct, TimeSpan? inactivityTimeout = null)
    {
        var timeout = inactivityTimeout ?? DefaultInactivityTimeout;
        using var linked = CancellationTokenSource.CreateLinkedTokenSource(ct);
        linked.CancelAfter(timeout);
        try
        {
            return await stream.ReadAsync(buffer, linked.Token).ConfigureAwait(false);
        }
        catch (OperationCanceledException) when (!ct.IsCancellationRequested && linked.IsCancellationRequested)
        {
            throw new DownloadStallTimeoutException($"Download stalled: no data received for {FormatSeconds(timeout)}s");
        }
    }

    private static string FormatSeconds(TimeSpan timeout)
    {
        var seconds = timeout.TotalSeconds;
        if (Math.Abs(seconds - Math.Round(seconds)) < 0.001)
        {
            return ((int)Math.Round(seconds)).ToString(CultureInfo.InvariantCulture);
        }
        return seconds.ToString("0.##", CultureInfo.InvariantCulture);
    }
}
