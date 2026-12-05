using System.Globalization;
using System.Net;

namespace Gannet.Core.Engine;

public enum ResumeValidationOutcome
{
    ValidPartialResume,
    RestartFromBeginningRequired,
    RangeNotSatisfiable,
    InvalidServerResponse
}

/// <summary>
/// WP-2.1 If-Range / ETag / Last-Modified validation (REQ-ENG-005).
/// Weak ETags (W/) are never sent in If-Range per RFC 9110.
/// </summary>
public static class ResumeValidator
{
    public static (string Range, string? IfRange) BuildResumeHeaders(
        long resumeOffset, long? endOffset, string? entityTag, string? lastModified)
    {
        if (resumeOffset < 0) throw new ArgumentOutOfRangeException(nameof(resumeOffset));
        var range = endOffset.HasValue && endOffset.Value >= resumeOffset
            ? $"bytes={resumeOffset}-{endOffset.Value}"
            : $"bytes={resumeOffset}-";
        string? ifRange = null;
        if (!string.IsNullOrWhiteSpace(entityTag) && !entityTag.StartsWith("W/", StringComparison.OrdinalIgnoreCase))
            ifRange = entityTag;
        else if (!string.IsNullOrWhiteSpace(lastModified))
            ifRange = lastModified;
        return (range, ifRange);
    }

    public static ResumeValidationOutcome Validate(
        HttpStatusCode status,
        string? contentRange,
        string? responseETag,
        long expectedStart,
        long expectedTotal,
        string? savedStrongETag = null)
    {
        switch (status)
        {
            case HttpStatusCode.OK:
                return ResumeValidationOutcome.RestartFromBeginningRequired;
            case HttpStatusCode.RequestedRangeNotSatisfiable:
                return ResumeValidationOutcome.RangeNotSatisfiable;
            case HttpStatusCode.PartialContent:
                break;
            default:
                return ResumeValidationOutcome.InvalidServerResponse;
        }

        if (!TryParseContentRange(contentRange, out var start, out var end, out var total)
            || start != expectedStart || end < start || (expectedTotal > 0 && total != expectedTotal))
            return ResumeValidationOutcome.InvalidServerResponse;

        if (!string.IsNullOrWhiteSpace(responseETag)
            && !responseETag.StartsWith("W/", StringComparison.OrdinalIgnoreCase)
            && !string.IsNullOrWhiteSpace(savedStrongETag)
            && !string.Equals(responseETag, savedStrongETag, StringComparison.Ordinal))
            return ResumeValidationOutcome.RestartFromBeginningRequired;

        return ResumeValidationOutcome.ValidPartialResume;
    }

    private static bool TryParseContentRange(string? value, out long start, out long end, out long total)
    {
        start = end = total = 0;
        if (string.IsNullOrWhiteSpace(value) || !value.StartsWith("bytes ", StringComparison.OrdinalIgnoreCase)) return false;
        var parts = value[6..].Split('/');
        if (parts.Length != 2) return false;
        var range = parts[0].Split('-');
        if (range.Length != 2) return false;
        return long.TryParse(range[0], NumberStyles.None, CultureInfo.InvariantCulture, out start)
            && long.TryParse(range[1], NumberStyles.None, CultureInfo.InvariantCulture, out end)
            && long.TryParse(parts[1], NumberStyles.None, CultureInfo.InvariantCulture, out total);
    }
}
