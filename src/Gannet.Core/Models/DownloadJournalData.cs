namespace Gannet.Core.Models;

public sealed class DownloadJournalData
{
    public string Url { get; set; } = string.Empty;
    public long TotalSize { get; set; }
    public bool AcceptRanges { get; set; }
    // Server-provided name from Content-Disposition. The shell only uses it
    // when the capture itself had no useful filename (for example Drive's
    // extensionless /download endpoint).
    public string? FileName { get; set; }
    public string? ETag { get; set; }
    public string? LastModified { get; set; }
    public DateTime StartedAt { get; set; }
    public DateTime SavedAt { get; set; }
    public List<SegmentState> Segments { get; set; } = [];
}
