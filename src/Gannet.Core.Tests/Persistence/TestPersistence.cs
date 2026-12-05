using Gannet.Core.Persistence;

namespace Gannet.Core.Tests.Persistence;

internal static class TestPersistence
{
    public static PersistenceOptions NewOptions()
    {
        var root = Path.Combine(Path.GetTempPath(), "gannet-wp11-tests", Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(Path.Combine(root, "state"));
        return new PersistenceOptions { DataRootPath = root };
    }

    public static void Cleanup(PersistenceOptions options)
    {
        try { if (Directory.Exists(options.DataRootPath)) Directory.Delete(options.DataRootPath, recursive: true); }
        catch { }
    }
}

internal sealed class FakeTimeProvider : TimeProvider
{
    private DateTimeOffset _now;
    public FakeTimeProvider(DateTimeOffset? start = null) => _now = start ?? new DateTimeOffset(2026, 11, 24, 8, 0, 0, TimeSpan.Zero);
    public void Advance(TimeSpan delta) => _now += delta;
    public override DateTimeOffset GetUtcNow() => _now;
}

internal sealed class TestDownload
{
    public Guid DownloadId { get; set; }
    public int State { get; set; } = 1;
    public string TargetPath { get; set; } = "";
    public string JournalPath { get; set; } = "";
}
