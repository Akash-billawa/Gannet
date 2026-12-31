using Gannet.TestSupport;
using Xunit;

namespace Gannet.Core.Tests.TestSupport;

public sealed class TempDirTests
{
    [Fact]
    public void TempDir_CreatesUnderTempWithGannetPrefix_AndDisposeRemovesDirectoryWithFile()
    {
        string path;
        using (var temp = new TempDir("unit"))
        {
            path = temp.Path;
            Assert.True(Directory.Exists(path));
            var dirName = Path.GetFileName(path.TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar));
            Assert.StartsWith("gannet-unit-", dirName, StringComparison.OrdinalIgnoreCase);

            var expectedParent = Path.GetFullPath(Path.GetTempPath())
                .TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar);
            var actualParent = Path.GetFullPath(Path.GetDirectoryName(path)!)
                .TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar);
            Assert.Equal(expectedParent, actualParent, ignoreCase: true);

            File.WriteAllText(Path.Combine(path, "sample.txt"), "data");
        }

        Assert.False(Directory.Exists(path));
    }

    [Fact]
    public void TryDelete_RemovesExistingDirectoryWithNestedFile_AndReturnsTrueWhenMissing()
    {
        var temp = new TempDir("trydelete");
        var nested = Path.Combine(temp.Path, "nested");
        Directory.CreateDirectory(nested);
        File.WriteAllText(Path.Combine(nested, "file.bin"), "payload");

        Assert.True(TempDir.TryDelete(temp.Path));
        Assert.False(Directory.Exists(temp.Path));
        Assert.True(TempDir.TryDelete(temp.Path));
    }
}
