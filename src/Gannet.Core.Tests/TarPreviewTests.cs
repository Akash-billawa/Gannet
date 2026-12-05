using System.Text;
using Gannet.Core.Engine;

namespace Gannet.Core.Tests;

public class TarPreviewTests
{
    [Fact]
    public void Lists_Members_With_Sizes_And_Directories()
    {
        var tar = Tar(
            ("mrrobot.ovf", 4096, '0'),
            ("mrrobot.mf", 128, '0'),
            ("disks", 0, '5'),
            ("mrrobot-disk1.vmdk", 733_000, '0'));

        var result = TarPreview.Parse(tar);

        Assert.True(result.Available, result.Error);
        Assert.False(result.Truncated);
        Assert.Equal(4, result.TotalEntries);
        Assert.Collection(result.Entries,
            e =>
            {
                Assert.Equal("mrrobot.ovf", e.Name);
                Assert.Equal(4096, e.Size);
                Assert.False(e.IsDirectory);
                Assert.NotNull(e.Modified);
            },
            e => Assert.Equal("mrrobot.mf", e.Name),
            e =>
            {
                Assert.Equal("disks", e.Name);
                Assert.True(e.IsDirectory);
            },
            e => Assert.Equal(733_000, e.Size));
    }

    [Fact]
    public void Stops_When_The_Preview_Window_Ends_Mid_Archive()
    {
        // Only the header of a member whose data lies past the window: the
        // member is still listed, the result says the archive continues.
        var tar = Tar(("mrrobot-disk1.vmdk", 8L << 20, '0'));

        var result = TarPreview.Parse(tar.AsSpan(0, 512).ToArray());

        Assert.True(result.Available, result.Error);
        Assert.True(result.Truncated);
        Assert.Equal(8L << 20, Assert.Single(result.Entries).Size);
    }

    [Fact]
    public void Reads_Gnu_Base256_Sizes()
    {
        var tar = Tar(("huge.vmdk", 12_884_901_888L, '0'));

        var result = TarPreview.Parse(tar);

        Assert.True(result.Available, result.Error);
        Assert.Equal(12_884_901_888L, Assert.Single(result.Entries).Size);
    }

    [Fact]
    public void Joins_The_Ustar_Prefix_To_The_Name()
    {
        var tar = Tar("vmware", ("mrrobot.ovf", 512, '0'));

        var result = TarPreview.Parse(tar);

        Assert.True(result.Available, result.Error);
        Assert.Equal("vmware/mrrobot.ovf", Assert.Single(result.Entries).Name);
    }

    [Fact]
    public void Skips_Pax_Headers()
    {
        var tar = Tar(
            ("././@PaxHeader", 100, 'x'),
            ("real.ovf", 64, '0'));

        var result = TarPreview.Parse(tar);

        Assert.True(result.Available, result.Error);
        Assert.Equal("real.ovf", Assert.Single(result.Entries).Name);
    }

    [Fact]
    public void Rejects_Non_Tar_Bytes()
    {
        var garbage = TarPreview.Parse(TestContent.MakeContent(4096, 9));
        Assert.False(garbage.Available);
        Assert.False(string.IsNullOrWhiteSpace(garbage.Error));

        var tooSmall = TarPreview.Parse(new byte[100]);
        Assert.False(tooSmall.Available);
        Assert.False(string.IsNullOrWhiteSpace(tooSmall.Error));
    }

    [Theory]
    [InlineData(true, true, 1024, true)]
    [InlineData(false, true, 1024, false)]
    [InlineData(true, false, 1024, false)]
    [InlineData(true, true, 511, false)]
    public void PreviewGating_RequiresHttpAndRangeSupport(bool http, bool ranges, long size, bool expected)
    {
        Assert.Equal(expected, TarPreview.IsPreviewable(http, ranges, size));
    }

    private static byte[] Tar(params (string Name, long Size, char Type)[] members) =>
        Tar(null, members);

    private static byte[] Tar(string? prefix, params (string Name, long Size, char Type)[] members)
    {
        using var stream = new MemoryStream();
        foreach (var (name, size, type) in members)
        {
            var header = new byte[512];
            Encoding.ASCII.GetBytes(name, header.AsSpan(0, 100));
            if (prefix is not null) Encoding.ASCII.GetBytes(prefix, header.AsSpan(345, 155));
            WriteNumber(header, 124, size);
            WriteNumber(header, 136, 1_700_000_000);
            header[156] = (byte)type;
            Encoding.ASCII.GetBytes("ustar", header.AsSpan(257, 5));
            header[263] = (byte)'0';
            header[264] = (byte)'0';
            stream.Write(header);
            var padded = (size + 511) / 512 * 512;
            // Payload blocks are never parsed; cap them so a multi-gigabyte
            // member does not materialize inside the fixture.
            stream.Write(new byte[padded <= 1 << 20 ? padded : 512]);
        }
        // End-of-archive marker: two zero blocks.
        stream.Write(new byte[1024]);
        return stream.ToArray();
    }

    private static void WriteNumber(byte[] header, int at, long value)
    {
        if (value > 0x1FFFFFFFFL)
        {
            // GNU base-256: 0x80 marker plus an 88-bit big-endian value.
            header[at] = 0x80;
            for (var i = 0; i < 11; i++)
                header[at + 11 - i] = (byte)(value >> (8 * i));
            return;
        }
        var octal = Convert.ToString(value, 8).PadLeft(11, '0');
        Encoding.ASCII.GetBytes(octal, header.AsSpan(at, 11));
        header[at + 11] = 0;
    }
}
