using System;
using Xunit;

namespace Gannet.Shell.Tests;

// Guards the release contract: the assembly version must always have a
// matching section in the bundled changelog, so an update can explain itself.
public sealed class ChangelogReleaseContractTests
{
    [Fact]
    public void BundledChangelog_HasSectionForCurrentShellVersion()
    {
        var version = typeof(App).Assembly.GetName().Version?.ToString(3);
        Assert.False(string.IsNullOrWhiteSpace(version));

        var (text, available) = ChangelogDigest.ReadBundled();
        Assert.True(available, "The bundled CHANGELOG.md must be copied beside the test binaries.");

        var section = ChangelogDigest.ExtractVersionSection(text, version!);
        Assert.NotNull(section);
        Assert.Contains("## [" + version + "]", section, StringComparison.Ordinal);
    }
}
