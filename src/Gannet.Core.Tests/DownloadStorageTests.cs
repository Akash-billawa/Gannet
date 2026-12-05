using System;
using System.IO;
using Gannet.Core.Engine;
using Xunit;

namespace Gannet.Core.Tests;

public class DownloadStorageTests : IDisposable
{
    private readonly string _scratch;
    private readonly string _defaultRoot;

    public DownloadStorageTests()
    {
        _scratch = Path.Combine(Path.GetTempPath(), "gannet-storage-" + Guid.NewGuid().ToString("N"));
        _defaultRoot = Path.Combine(_scratch, "default-root");
        Directory.CreateDirectory(_scratch);
    }

    public void Dispose()
    {
        try { if (Directory.Exists(_scratch)) Directory.Delete(_scratch, recursive: true); } catch { }
    }

    [Fact]
    public void BlankConfiguredPath_UsesAndCreatesTheDefaultRoot()
    {
        var resolved = DownloadStorage.ResolveTempRoot("   ", _defaultRoot);

        Assert.Equal(Path.GetFullPath(_defaultRoot), resolved);
        Assert.True(Directory.Exists(resolved));
    }

    [Fact]
    public void AbsoluteCreatablePath_IsReturnedNormalized()
    {
        var configured = Path.Combine(_scratch, "configured", "child");

        var resolved = DownloadStorage.ResolveTempRoot(configured, _defaultRoot);

        Assert.Equal(Path.GetFullPath(configured), resolved);
        Assert.True(Directory.Exists(resolved));
    }

    [Fact]
    public void RelativePath_IsRejectedAndFallsBackToDefault()
    {
        var resolved = DownloadStorage.ResolveTempRoot(Path.Combine("relative", "temp"), _defaultRoot);

        Assert.Equal(Path.GetFullPath(_defaultRoot), resolved);
        Assert.True(Directory.Exists(resolved));
    }

    [Fact]
    public void PathBeneathARegularFile_FallsBackToDefault()
    {
        var file = Path.Combine(_scratch, "a-file.txt");
        File.WriteAllText(file, "not a directory");
        var bogus = file + Path.DirectorySeparatorChar + "child";

        var resolved = DownloadStorage.ResolveTempRoot(bogus, _defaultRoot);

        Assert.Equal(Path.GetFullPath(_defaultRoot), resolved);
    }

    [Fact]
    public void TryCreateConfigured_ReportsAUsableBlankPath()
    {
        Assert.True(DownloadStorage.TryCreateConfigured("", out var resolved, out var error, _defaultRoot));

        Assert.Null(error);
        Assert.Equal(Path.GetFullPath(_defaultRoot), resolved);
        Assert.True(Directory.Exists(resolved));
    }

    [Fact]
    public void TryCreateConfigured_RejectsRelativePaths()
    {
        Assert.False(DownloadStorage.TryCreateConfigured("not/absolute", out var resolved,
            out var error, _defaultRoot));

        Assert.Equal(Path.GetFullPath(_defaultRoot), resolved);
        Assert.NotNull(error);
    }

    [Fact]
    public void EffectiveDefaultRoot_HonorsExplicitOverride()
    {
        var overrideRoot = Path.Combine(_scratch, "override");

        Assert.Equal(Path.GetFullPath(overrideRoot), DownloadStorage.EffectiveDefaultRoot(overrideRoot));
    }
}
