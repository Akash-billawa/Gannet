using System.Globalization;
using System.Net;
using System.Net.Sockets;
using System.Security;
using System.Security.Authentication;

namespace ReaDM.Core.Networking;

public sealed record RetryDecision(bool ShouldRetry, TimeSpan Delay, int NextAttempt, string Reason);

/// <summary>
/// WP-2.2 exponential backoff with Retry-After parsing and a hard non-retryable
/// gate (REQ-ENG-009). Max 5 retries; backoff 2,4,8,16,32 s capped at 60 s.
/// </summary>
public sealed class RetryPolicy
{
    public const int MaxRetries = 5;
    private static readonly TimeSpan MaxBackoff = TimeSpan.FromSeconds(60);
    private static readonly TimeSpan MaxRetryAfter = TimeSpan.FromSeconds(300);
    private readonly TimeProvider _time;
    private readonly double _jitterFraction;
    private readonly Func<double> _jitterSource;
    private static readonly int[] NonRetryableStatuses = { 400, 401, 403, 404, 410, 416 };

    public RetryPolicy(TimeProvider? timeProvider = null, double jitterFraction = 0.10, Func<double>? jitterSource = null)
    {
        _time = timeProvider ?? TimeProvider.System;
        _jitterFraction = Math.Clamp(jitterFraction, 0, 1);
        _jitterSource = jitterSource ?? (() => Random.Shared.NextDouble() * 2 - 1);
    }

    public RetryDecision Evaluate(int attempt, Exception? exception = null, HttpStatusCode? status = null,
        string? retryAfter = null, CancellationToken callerCancellation = default)
    {
        if (callerCancellation.IsCancellationRequested)
            return new RetryDecision(false, TimeSpan.Zero, attempt, "user cancellation");
        if (status is not null && NonRetryableStatuses.Contains((int)status.Value))
            return new RetryDecision(false, TimeSpan.Zero, attempt, $"HTTP {(int)status.Value} is not retryable");
        if (exception is not null && IsNonRetryableException(exception))
            return new RetryDecision(false, TimeSpan.Zero, attempt, exception.GetType().Name);
        if (attempt > MaxRetries)
            return new RetryDecision(false, TimeSpan.Zero, attempt, "retry limit reached");

        var delay = ParseRetryAfter(retryAfter) ?? Exponential(attempt);
        return new RetryDecision(true, delay, attempt + 1, "transient failure");
    }

    private TimeSpan Exponential(int attempt)
    {
        var seconds = Math.Min(MaxBackoff.TotalSeconds, Math.Pow(2, Math.Max(1, attempt)));
        var jitter = 1 + _jitterSource() * _jitterFraction;
        return TimeSpan.FromSeconds(Math.Min(60, seconds * jitter));
    }

    private TimeSpan? ParseRetryAfter(string? value)
    {
        if (string.IsNullOrWhiteSpace(value)) return null;
        if (int.TryParse(value, NumberStyles.None, CultureInfo.InvariantCulture, out var seconds) && seconds >= 0)
            return TimeSpan.FromSeconds(Math.Min(300, seconds)); // server asking >300 s is capped, not ignored
        if (DateTimeOffset.TryParseExact(value, "R", CultureInfo.InvariantCulture,
                DateTimeStyles.AssumeUniversal, out var date))
        {
            var delta = date - _time.GetUtcNow();
            return TimeSpan.FromSeconds(Math.Clamp(delta.TotalSeconds, 0, 300));
        }
        return null; // unparseable -> exponential fallback
    }

    private static bool IsNonRetryableException(Exception ex) => ex switch
    {
        AuthenticationException => true,
        UnauthorizedAccessException => true,
        SecurityException => true,
        InvalidOperationException => true,
        DownloadStallTimeoutException => false,
        SocketException => false,
        IOException => false,
        TaskCanceledException => false,
        HttpRequestException => false,
        _ => false
    };
}
