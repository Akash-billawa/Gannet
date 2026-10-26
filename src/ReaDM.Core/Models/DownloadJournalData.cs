namespace ReaDM.Core.Models;

public sealed class DownloadJournalData
{
    public string Url { get; set; } = string.Empty;
    public long TotalSize { get; set; }
    public bool AcceptRanges { get; set; }
    public string? ETag { get; set; }
    public string? LastModified { get; set; }
    public DateTime StartedAt { get; set; }
    public DateTime SavedAt { get; set; }
    public List<SegmentState> Segments { get; set; } = [];
}
