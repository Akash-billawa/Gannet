using Gannet.Core.Updates;
using Xunit;

namespace Gannet.Core.Tests.Updates;

public class SemanticVersionTests
{
    [Fact]
    public void NumericOrdering_PatchAndMinorRollovers_CompareNumerically()
    {
        Assert.True(SemanticVersion.TryParse("1.0.9", out var v109));
        Assert.True(SemanticVersion.TryParse("1.0.10", out var v1010));
        Assert.True(SemanticVersion.TryParse("1.1.0", out var v110));

        Assert.True(v109 < v1010);
        Assert.True(v1010 < v110);
        Assert.True(v109 < v110);
        Assert.True(v1010 > v109);

        Assert.True(v109.CompareTo(v1010) < 0);
        Assert.True(v1010.CompareTo(v110) < 0);
        Assert.True(v109.CompareTo(v110) < 0);
        Assert.True(v1010.CompareTo(v109) > 0);

        Assert.True(v1010 == new SemanticVersion(1, 0, 10));
        Assert.Equal(0, v1010.CompareTo(new SemanticVersion(1, 0, 10)));
    }

    [Fact]
    public void TryParse_PrereleaseAndBuildSuffixes_ReturnsFalse()
    {
        Assert.False(SemanticVersion.TryParse("1.1.0-rc1", out _));
        Assert.False(SemanticVersion.TryParse("1.1.0-rc.1", out _));
        Assert.False(SemanticVersion.TryParse("v1.1.0-beta", out _));
        Assert.False(SemanticVersion.TryParse("1.1.0-rc1+build5", out _));

        Assert.True(SemanticVersion.TryParse("v1.1.0", out var parsed));
        Assert.Equal(new SemanticVersion(1, 1, 0), parsed);
    }
}
