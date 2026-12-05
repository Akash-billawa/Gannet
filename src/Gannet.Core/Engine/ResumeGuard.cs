using System.Globalization;
using Gannet.Core.Models;

namespace Gannet.Core.Engine;

public enum ResumeDecision
{
    Continue,
    Restart
}

// Pure resume-integrity policy: a saved journal may only be reused when the
// current server object is still the one the partial file was built from.
// The shell supplies the fresh probe; this type never touches disk or network.
public static class ResumeGuard
{
    public static ResumeDecision Decide(DownloadJournalData journal, DownloadJournalData probe,
        bool ignoreModificationTime)
    {
        // A different length is a different object, regardless of validators
        // or the user's ignore-modification-time preference.
        if (journal.TotalSize != probe.TotalSize) return ResumeDecision.Restart;

        // Strong/weak ETags are only comparable when both sides provide one;
        // a missing validator is not evidence of a change.
        if (!string.IsNullOrWhiteSpace(journal.ETag)
            && !string.IsNullOrWhiteSpace(probe.ETag)
            && !string.Equals(journal.ETag, probe.ETag, StringComparison.Ordinal))
        {
            return ResumeDecision.Restart;
        }

        // The saved plan needs ranges; if the server stopped honoring them the
        // partial offsets can no longer be completed.
        if (journal.AcceptRanges && !probe.AcceptRanges) return ResumeDecision.Restart;

        // Last-Modified alone is advisory (many servers synthesize it), so the
        // ignore option can suppress only this check.
        if (!ignoreModificationTime
            && LastModifiedChanged(journal.LastModified, probe.LastModified))
        {
            return ResumeDecision.Restart;
        }

        return ResumeDecision.Continue;
    }

    private static bool LastModifiedChanged(string? saved, string? current)
    {
        if (string.IsNullOrWhiteSpace(saved) || string.IsNullOrWhiteSpace(current)) return false;
        if (TryParseInstant(saved, out var savedAt) && TryParseInstant(current, out var currentAt))
        {
            return savedAt != currentAt;
        }
        return !string.Equals(saved, current, StringComparison.Ordinal);
    }

    private static bool TryParseInstant(string value, out DateTimeOffset parsed) =>
        DateTimeOffset.TryParse(value, CultureInfo.InvariantCulture,
            DateTimeStyles.AssumeUniversal | DateTimeStyles.AdjustToUniversal, out parsed);
}
