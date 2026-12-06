using Gannet.Core.Security;
using Xunit;

namespace Gannet.Core.Tests.Security;

public class FilenameSanitizerTests
{
    private readonly FilenameSanitizer _sanitizer = new();

    [Theory]
    [InlineData("../../evil.exe", "evil.exe")]
    [InlineData(@"C:\Windows\System32\cmd.exe", "cmd.exe")]
    [InlineData(@"..\a/b\c.zip", "c.zip")]
    [InlineData("invoice_\u202Efdp.exe", "invoice_fdp.exe")]
    [InlineData("doc.pdf:payload.exe", "doc.pdf_payload.exe")]
    [InlineData("CON", "_CON")]
    [InlineData("NUL.txt", "_NUL.txt")]
    [InlineData("COM1.tar.gz", "_COM1.tar.gz")]
    [InlineData("lpt9.", "_lpt9")]
    [InlineData("aux   ", "_aux")]
    public void SanitizesAdversarialNames(string input, string expected)
        => Assert.Equal(expected, _sanitizer.Sanitize(input).SafeFileName);

    [Fact]
    public void ContentDisposition_Rfc5987_TakesPrecedence()
    {
        var result = _sanitizer.Sanitize("attachment; filename=\"fallback.txt\"; filename*=UTF-8''report%20final.pdf");
        Assert.Equal("report final.pdf", result.SafeFileName);
    }

    [Fact]
    public void ContentDisposition_QuotedFilename_IsParsed()
        => Assert.Equal("quoted name.txt", _sanitizer.Sanitize("attachment; filename=\"quoted name.txt\"").SafeFileName);

    [Fact]
    public void LengthCap_PreservesExtension()
    {
        var input = new string('a', 300) + ".tar.gz";
        var result = _sanitizer.Sanitize(input);
        Assert.Equal(180, result.SafeFileName.Length);
        Assert.EndsWith(".gz", result.SafeFileName);
    }

    [Fact]
    public void Fuzz200_AdversarialStrings_ProduceOnlySafeCharacters()
    {
        var random = new Random(20261124);
        var dangerous = new[] { '/', '\\', ':', '\0', '\r', '\n', '<', '>', '"', '|', '?', '*',
            '\u202E', '\u202A', '\u2066', '\u200B', '\uFEFF' };
        for (var i = 0; i < 200; i++)
        {
            var chars = new char[random.Next(1, 60)];
            for (var j = 0; j < chars.Length; j++)
                chars[j] = random.Next(3) == 0 ? dangerous[random.Next(dangerous.Length)] : (char)random.Next(0x20, 0x7F);
            var output = _sanitizer.Sanitize(new string(chars)).SafeFileName;
            Assert.NotEmpty(output);
            Assert.DoesNotContain('/', output);
            Assert.DoesNotContain('\\', output);
            Assert.DoesNotContain(':', output);
            Assert.All(output, c => Assert.False(c < 0x20 || c == 0x7F || c is >= '\u202A' and <= '\u202E' or >= '\u2066' and <= '\u2069' or '\u200B' or '\uFEFF'));
        }
    }
}
