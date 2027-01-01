using System.Diagnostics;
using Gannet.Core.Processes;

namespace Gannet.Core.Tests;

public sealed class SafeChildWorkingDirectoryTests : IDisposable
{
    private readonly string _sandboxRoot;

    public SafeChildWorkingDirectoryTests()
    {
        _sandboxRoot = Path.Combine(Path.GetTempPath(), "gannet-safe-cwd-tests-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(_sandboxRoot);
    }

    public void Dispose()
    {
        try
        {
            if (Directory.Exists(_sandboxRoot))
                Directory.Delete(_sandboxRoot, recursive: true);
        }
        catch
        {
            // Best-effort cleanup of temp test directory.
        }
    }

    [Fact]
    public void Resolve_SafePreferredDirectory_IsKept()
    {
        var installRoot = CreateDir("Gannet");
        var safeDir = CreateDir("Downloads");

        var resolved = SafeChildWorkingDirectory.Resolve(safeDir, installRoot);

        Assert.Equal(safeDir, resolved);
    }

    [Fact]
    public void Resolve_PreferredEqualToProtectedRoot_ReturnsTempPath()
    {
        var installRoot = CreateDir("Gannet");

        var resolved = SafeChildWorkingDirectory.Resolve(installRoot, installRoot);

        Assert.Equal(Path.GetTempPath(), resolved);
    }

    [Fact]
    public void Resolve_PreferredSubdirectoryOfProtectedRoot_ReturnsTempPath()
    {
        var installRoot = CreateDir("Gannet");
        var appDir = CreateDir(Path.Combine("Gannet", "app"));

        var resolved = SafeChildWorkingDirectory.Resolve(appDir, installRoot);

        Assert.Equal(Path.GetTempPath(), resolved);
    }

    [Fact]
    public void Resolve_CaseInsensitiveAndTrailingSeparator_ReturnsTempPath()
    {
        var installRoot = CreateDir("Gannet");
        var appDir = CreateDir(Path.Combine("Gannet", "app"));
        var upperTrailing = appDir.ToUpperInvariant() + Path.DirectorySeparatorChar;
        var rootTrailing = installRoot + Path.DirectorySeparatorChar;

        Assert.Equal(Path.GetTempPath(), SafeChildWorkingDirectory.Resolve(upperTrailing, rootTrailing));
        Assert.Equal(Path.GetTempPath(), SafeChildWorkingDirectory.Resolve(installRoot.ToLowerInvariant() + Path.DirectorySeparatorChar, installRoot));
    }

    [Fact]
    public void Resolve_SiblingPrefixDirectory_IsNotInsideProtectedRoot()
    {
        var installRoot = CreateDir("Gannet");
        var siblingDir = CreateDir("Gannet2");
        var siblingSubDir = CreateDir(Path.Combine("Gannet2", "app"));

        Assert.False(SafeChildWorkingDirectory.IsInsideProtectedRoot(siblingDir, installRoot));
        Assert.False(SafeChildWorkingDirectory.IsInsideProtectedRoot(siblingSubDir, installRoot));
        Assert.Equal(siblingDir, SafeChildWorkingDirectory.Resolve(siblingDir, installRoot));
        Assert.Equal(siblingSubDir, SafeChildWorkingDirectory.Resolve(siblingSubDir, installRoot));
    }

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData("   ")]
    [InlineData("relative\\path")]
    [InlineData(".")]
    public void Resolve_InvalidOrRelativePreferred_ReturnsTempPath(string? preferred)
    {
        var installRoot = CreateDir("Gannet");

        var resolved = SafeChildWorkingDirectory.Resolve(preferred, installRoot);

        Assert.Equal(Path.GetTempPath(), resolved);
    }

    [Fact]
    public void Resolve_NonExistentDirectory_ReturnsTempPath()
    {
        var installRoot = CreateDir("Gannet");
        var missing = Path.Combine(_sandboxRoot, "does-not-exist");

        var resolved = SafeChildWorkingDirectory.Resolve(missing, installRoot);

        Assert.Equal(Path.GetTempPath(), resolved);
    }

    [Fact]
    public void IsInsideProtectedRoot_HandlesNullAndTraversalCorrectly()
    {
        var installRoot = CreateDir("Gannet");
        CreateDir(Path.Combine("Gannet", "app"));
        var siblingDir = CreateDir("Gannet2");

        Assert.False(SafeChildWorkingDirectory.IsInsideProtectedRoot(installRoot, null));
        Assert.False(SafeChildWorkingDirectory.IsInsideProtectedRoot(null, installRoot));
        Assert.False(SafeChildWorkingDirectory.IsInsideProtectedRoot("", installRoot));
        Assert.False(SafeChildWorkingDirectory.IsInsideProtectedRoot("app", installRoot));

        var escapeToSibling = Path.Combine(installRoot, "..", "Gannet2");
        var enterFromSibling = Path.Combine(siblingDir, "..", "Gannet", "app");
        Assert.False(SafeChildWorkingDirectory.IsInsideProtectedRoot(escapeToSibling, installRoot));
        Assert.True(SafeChildWorkingDirectory.IsInsideProtectedRoot(enterFromSibling, installRoot));
    }

    [Fact]
    public void Apply_SetsWorkingDirectoryAndPreservesAllOtherProperties()
    {
        var safeDir = CreateDir("SafeDownloads");
        var psi = new ProcessStartInfo
        {
            FileName = "explorer.exe",
            Arguments = "/select,\"C:\\temp\\file.bin\"",
            UseShellExecute = true,
            CreateNoWindow = true,
            RedirectStandardOutput = false,
            RedirectStandardError = false
        };

        var returned = SafeChildWorkingDirectory.Apply(psi, safeDir);

        Assert.Same(psi, returned);
        Assert.Equal(safeDir, psi.WorkingDirectory);
        Assert.Equal("explorer.exe", psi.FileName);
        Assert.Equal("/select,\"C:\\temp\\file.bin\"", psi.Arguments);
        Assert.True(psi.UseShellExecute);
        Assert.True(psi.CreateNoWindow);
        Assert.False(psi.RedirectStandardOutput);
        Assert.False(psi.RedirectStandardError);
    }

    [Fact]
    public void Apply_NullPreferred_SetsTempPathAndPreservesArgumentList()
    {
        var psi = new ProcessStartInfo
        {
            FileName = "aria2c.exe",
            UseShellExecute = false,
            CreateNoWindow = true,
            RedirectStandardOutput = true,
            RedirectStandardError = true
        };
        psi.ArgumentList.Add("--version");

        SafeChildWorkingDirectory.Apply(psi);

        Assert.Equal(Path.GetTempPath(), psi.WorkingDirectory);
        Assert.Equal("aria2c.exe", psi.FileName);
        Assert.False(psi.UseShellExecute);
        Assert.True(psi.CreateNoWindow);
        Assert.True(psi.RedirectStandardOutput);
        Assert.True(psi.RedirectStandardError);
        Assert.Equal(new[] { "--version" }, psi.ArgumentList);
    }

    [Fact]
    public void Apply_NullStartInfo_ThrowsArgumentNullException()
    {
        Assert.Throws<ArgumentNullException>(() => SafeChildWorkingDirectory.Apply(null!));
    }

    [Fact]
    public void DetectInstallRoot_FindsRootWithInstallVersionJsonInBaseOrParent()
    {
        var installRoot = CreateDir("FakeInstall");
        var appDir = CreateDir(Path.Combine("FakeInstall", "app"));
        File.WriteAllText(Path.Combine(installRoot, "install-version.json"), "{}");

        Assert.Equal(installRoot, SafeChildWorkingDirectory.DetectInstallRoot(installRoot));
        Assert.Equal(installRoot, SafeChildWorkingDirectory.DetectInstallRoot(installRoot + Path.DirectorySeparatorChar));
        Assert.Equal(installRoot, SafeChildWorkingDirectory.DetectInstallRoot(appDir));
        Assert.Equal(installRoot, SafeChildWorkingDirectory.DetectInstallRoot(appDir + Path.DirectorySeparatorChar));
    }

    [Theory]
    [InlineData("app")]
    [InlineData("host")]
    [InlineData("installer")]
    [InlineData("connector")]
    [InlineData("runtime")]
    public void DetectInstallRoot_WithoutVersionFile_UsesParentWithAppAndHost(string subDirName)
    {
        var installRoot = CreateDir("LayoutOnly");
        CreateDir(Path.Combine("LayoutOnly", "app"));
        CreateDir(Path.Combine("LayoutOnly", "host"));
        var subDir = CreateDir(Path.Combine("LayoutOnly", subDirName));

        Assert.Equal(installRoot, SafeChildWorkingDirectory.DetectInstallRoot(subDir));
    }

    [Fact]
    public void DetectInstallRoot_DevOrIncompleteFolder_ReturnsNull()
    {
        var devDir = CreateDir(Path.Combine("repo", "src", "Gannet.Core.Tests", "bin", "Release", "net10.0"));
        var loneApp = CreateDir(Path.Combine("incomplete", "app"));

        Assert.Null(SafeChildWorkingDirectory.DetectInstallRoot(devDir));
        Assert.Null(SafeChildWorkingDirectory.DetectInstallRoot(loneApp));
        Assert.Null(SafeChildWorkingDirectory.DetectInstallRoot(null));
        Assert.Null(SafeChildWorkingDirectory.DetectInstallRoot("relative/dir"));
    }

    [Fact]
    public void EnsureCurrentDirectoryOutsideInstallRoot_MovesOutOnlyWhenInside()
    {
        var originalCwd = Environment.CurrentDirectory;
        var installRoot = CreateDir("InstallRoot");
        var appDir = CreateDir(Path.Combine("InstallRoot", "app"));
        var safeDir = CreateDir("Outside");
        try
        {
            Environment.CurrentDirectory = appDir;
            SafeChildWorkingDirectory.EnsureCurrentDirectoryOutsideInstallRoot(installRoot);
            Assert.Equal(
                Path.TrimEndingDirectorySeparator(Path.GetFullPath(Path.GetTempPath())),
                Path.TrimEndingDirectorySeparator(Path.GetFullPath(Environment.CurrentDirectory)));

            Environment.CurrentDirectory = safeDir;
            SafeChildWorkingDirectory.EnsureCurrentDirectoryOutsideInstallRoot(installRoot);
            Assert.Equal(
                Path.TrimEndingDirectorySeparator(Path.GetFullPath(safeDir)),
                Path.TrimEndingDirectorySeparator(Path.GetFullPath(Environment.CurrentDirectory)));
        }
        finally
        {
            Environment.CurrentDirectory = originalCwd;
        }
    }

    private string CreateDir(string relativePath)
    {
        var fullPath = Path.Combine(_sandboxRoot, relativePath);
        Directory.CreateDirectory(fullPath);
        return fullPath;
    }
}
