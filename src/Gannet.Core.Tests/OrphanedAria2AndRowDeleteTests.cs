using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using Gannet.Core.Engine;
using Xunit;

namespace Gannet.Core.Tests;

// TASK 0.55 (Feature F14 / B8, spec - "Orphaned .aria2 Cleanup Tool &
// 3-Choice Row Delete"): pins the orphan scanner, the cleanup-mode file
// semantics (verified in real temp directories) and the deterministic audit
// line formats.
public sealed class OrphanedAria2AndRowDeleteTests : IDisposable
{
    private readonly string _root;

    public OrphanedAria2AndRowDeleteTests()
    {
        _root = Path.Combine(Path.GetTempPath(), "gannet-orphan-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(_root);
    }

    public void Dispose()
    {
        try { if (Directory.Exists(_root)) Directory.Delete(_root, recursive: true); } catch { }
    }

    private string NewFile(string relative, int size, string content = "x")
    {
        var path = Path.Combine(_root, relative);
        Directory.CreateDirectory(Path.GetDirectoryName(path)!);
        File.WriteAllText(path, content + new string('x', Math.Max(0, size - content.Length)));
        return path;
    }

    // ---------------- audit line format ----------------

    [Fact]
    public void RowDeleteAudit_FormatsDeterministicLine()
    {
        Assert.Equal(
            "row-delete: id=cycle-1 mode=PayloadAndControlFile payloadDeleted=true controlDeleted=true",
            RowDeleteAudit.RowDelete("cycle-1", RowDeleteCleanupMode.PayloadAndControlFile, true, true));
        Assert.Equal(
            "row-delete: id=cycle-2 mode=ControlFileOnly payloadDeleted=false controlDeleted=true",
            RowDeleteAudit.RowDelete("cycle-2", RowDeleteCleanupMode.ControlFileOnly, false, true));
        Assert.Equal(
            "row-delete: id=cycle-3 mode=NeitherKeepAllFiles payloadDeleted=false controlDeleted=false",
            RowDeleteAudit.RowDelete("cycle-3", RowDeleteCleanupMode.NeitherKeepAllFiles, false, false));
        Assert.Equal("orphan-aria2-cleanup: deleted=2", RowDeleteAudit.OrphanAria2Cleanup(2));
    }

    [Fact]
    public void RowDeleteCleanupMode_IsZeroBasedCancelFirst()
    {
        Assert.Equal(0, (int)RowDeleteCleanupMode.Cancel);
        Assert.Equal(1, (int)RowDeleteCleanupMode.NeitherKeepAllFiles);
        Assert.Equal(2, (int)RowDeleteCleanupMode.ControlFileOnly);
        Assert.Equal(3, (int)RowDeleteCleanupMode.PayloadAndControlFile);
    }

    // ---------------- orphan scanner ----------------

    [Fact]
    public void Scanner_FindsTwoOrphans_ActiveRowExcluded_AdjacentPayloadUntouched()
    {
        var active = NewFile("active.bin", 100);
        NewFile("active.bin.aria2", 30);
        var orphanOne = NewFile("orphan-one.bin.aria2", 20);
        NewFile("orphan-two.bin.aria2", 40);
        var adjacent = NewFile("orphan-one.bin", 50);

        var result = OrphanedAria2Scanner.Scan(
            new[] { _root },
            new[] { active },
            Array.Empty<string>());

        Assert.Equal(2, result.Orphans.Count);
        Assert.Contains(result.Orphans, o => string.Equals(o.Path, orphanOne, StringComparison.OrdinalIgnoreCase));
        Assert.DoesNotContain(result.Orphans, o => o.Path.Contains("active.bin", StringComparison.OrdinalIgnoreCase));
        Assert.Equal(1, result.ActiveControlFiles);
        // The scan itself never deletes: the adjacent payload is still there.
        Assert.True(File.Exists(adjacent));
    }

    [Fact]
    public void Scanner_MultiFileRootMarker_IsActive()
    {
        var rootDir = Path.Combine(_root, "gannet-root");
        var inner = Path.Combine(rootDir, "payload.bin");
        Directory.CreateDirectory(rootDir);
        File.WriteAllBytes(inner, Enumerable.Repeat((byte)'x', 100).ToArray());
        File.WriteAllBytes(rootDir + ".aria2", new byte[] { 1, 2, 3, 4 });
        File.WriteAllBytes(Path.Combine(rootDir, "inner-part.aria2"), new byte[] { 5, 6 });

        var result = OrphanedAria2Scanner.Scan(
            new[] { _root },
            new[] { inner },
            new[] { rootDir });

        Assert.Empty(result.Orphans);
        Assert.Equal(2, result.ActiveControlFiles);
    }

    [Fact]
    public void Scanner_TheSafetyGuard_RefusesNonAria2Paths()
    {
        Assert.False(OrphanedAria2Scanner.IsAria2Path("payload.bin"));
        Assert.False(OrphanedAria2Scanner.IsAria2Path(""));
        Assert.True(OrphanedAria2Scanner.IsAria2Path("a.aria2"));
        Assert.True(OrphanedAria2Scanner.IsAria2Path("a.ARIA2"));
    }

    [Fact]
    public void Scanner_InternalExcludeRoot_IsNeverReported()
    {
        var active = NewFile("active.bin", 10);
        var cacheDir = Path.Combine(_root, "metadata-cache");
        Directory.CreateDirectory(cacheDir);
        File.WriteAllText(Path.Combine(cacheDir, "cached.aria2"), "cached");

        var result = OrphanedAria2Scanner.Scan(
            new[] { _root },
            new[] { active },
            Array.Empty<string>(),
            new[] { cacheDir });

        Assert.Empty(result.Orphans);
        Assert.Equal(0, result.FilesScanned);
    }

    // ---------------- cleanup modes (real temp dirs) ----------------

    [Fact]
    public void ControlOnly_DeletesControlFile_KeepsPayloadAndParts()
    {
        var payload = NewFile("keep.bin", 100);
        var control = NewFile("keep.bin.aria2", 30);
        NewFile("keep.bin.ytdl", 10);
        NewFile("keep.bin.part1", 10);

        var result = Aria2RowCleanup.ControlOnly(payload);

        Assert.True(result.ControlDeleted);
        Assert.False(result.PayloadDeleted);
        Assert.False(File.Exists(control));
        Assert.True(File.Exists(payload));
        Assert.True(File.Exists(payload + ".ytdl"));
        Assert.True(File.Exists(payload + ".part1"));
    }

    [Fact]
    public void PayloadAndControl_DeletesPayloadAndControl_KeepsSiblings()
    {
        var payload = NewFile("drop.bin", 100);
        var control = NewFile("drop.bin.aria2", 30);
        var sibling = NewFile("other.txt", 20);
        NewFile("drop.bin.part1", 10);
        NewFile("drop.bin.ytdl", 10);

        var result = Aria2RowCleanup.PayloadAndControl(payload);

        Assert.True(result.PayloadDeleted);
        Assert.True(result.ControlDeleted);
        Assert.False(File.Exists(payload));
        Assert.False(File.Exists(control));
        Assert.False(File.Exists(payload + ".part1"));
        Assert.False(File.Exists(payload + ".ytdl"));
        Assert.True(File.Exists(sibling));
    }

    [Fact]
    public void Neither_DeletesNothing()
    {
        var payload = NewFile("keepme.bin", 100);
        var control = NewFile("keepme.bin.aria2", 10);

        var result = Aria2RowCleanup.Neither(payload);

        Assert.False(result.PayloadDeleted);
        Assert.False(result.ControlDeleted);
        Assert.True(File.Exists(payload));
        Assert.True(File.Exists(control));
    }

    [Fact]
    public void PayloadAndControl_MultiFileRoot_DeletesPayloadTreeAndMarker()
    {
        var rootDir = Path.Combine(_root, "pack-root");
        var inner = Path.Combine(rootDir, "a.bin");
        var sibling = NewFile("keep-me.txt", 20);
        Directory.CreateDirectory(rootDir);
        File.WriteAllBytes(inner, Enumerable.Repeat((byte)'x', 100).ToArray());
        File.WriteAllBytes(rootDir + ".aria2", new byte[] { 7, 7, 7 });
        var target = rootDir; // multi-file rows persist TargetPath as the payload root

        var result = Aria2RowCleanup.PayloadAndControl(target, "pack-root");

        Assert.True(result.PayloadDeleted);
        Assert.True(result.ControlDeleted);
        Assert.False(Directory.Exists(rootDir));
        Assert.False(File.Exists(rootDir + ".aria2"));
        Assert.True(File.Exists(sibling));
    }

    [Fact]
    public void PayloadAndControl_TraversalRoot_IsRejected_ParentUntouched()
    {
        var jobDir = Path.Combine(_root, "job");
        Directory.CreateDirectory(jobDir);
        var payload = Path.Combine(jobDir, "victim.bin");
        File.WriteAllBytes(payload, new byte[] { 1, 2, 3 });
        var siblingDir = Path.Combine(_root, "precious");
        Directory.CreateDirectory(siblingDir);
        File.WriteAllText(Path.Combine(siblingDir, "keep.txt"), "keep");

        foreach (var malicious in new[] { "..", "..\\other", "a/b", "/abs" })
        {
            // Regenerate the payload each iteration; the guard must reject the
            // malicious root and never delete the parent/sibling tree.
            File.WriteAllBytes(payload, new byte[] { 1, 2, 3 });
            var result = Aria2RowCleanup.PayloadAndControl(payload, malicious);
            Assert.False(result.ControlDeleted, $"root '{malicious}' must not delete any control file");
            Assert.True(Directory.Exists(_root), "job parent must survive");
            Assert.True(Directory.Exists(siblingDir), "sibling tree must survive");
            Assert.True(File.Exists(Path.Combine(siblingDir, "keep.txt")));
        }
    }

    [Fact]
    public void ControlOnly_MultiFileRoot_DeletesMarkerOnly_KeepsTree()
    {
        var rootDir = Path.Combine(_root, "pack-root");
        var inner = Path.Combine(rootDir, "a.bin");
        Directory.CreateDirectory(rootDir);
        File.WriteAllBytes(inner, Enumerable.Repeat((byte)'x', 100).ToArray());
        File.WriteAllBytes(rootDir + ".aria2", new byte[] { 9 });
        var target = rootDir;

        var result = Aria2RowCleanup.ControlOnly(target, "pack-root");

        Assert.True(result.ControlDeleted);
        Assert.False(result.PayloadDeleted);
        Assert.True(Directory.Exists(rootDir));
        Assert.True(File.Exists(inner));
        Assert.False(File.Exists(rootDir + ".aria2"));
    }
}
