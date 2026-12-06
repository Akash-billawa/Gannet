using System.Diagnostics;
using Gannet.Core.Security;
using Xunit;

namespace Gannet.Core.Tests.Security;

public class LogRedactorTests
{
    private readonly ILogRedactor _redactor = new LogRedactor();

    [Fact]
    public void Redact_ScrubsHeadersUserInfoQueryParamsAndJwts()
    {
        var jwt = "eyJhbGciOiJIUzI1NiJ9.eyJzdWIiOiIxMjM0NTY3ODkwIn0.abcDEF123456_-xyz";
        var input = $"Authorization: Bearer {jwt}\r\n" +
                    "Proxy-Authorization: Basic dXNlcjpwYXNz\r\n" +
                    "Cookie: session=abc123\r\n" +
                    "GET https://alice:s3cr3t@example.com/a?token=abc&x=1&X-Amz-Signature=xyz HTTP/1.1\r\n" +
                    "Set-Cookie: sid=deadbeef\r\n" +
                    $"trace: {jwt}";
        var output = _redactor.Redact(input);
        Assert.DoesNotContain(jwt, output);
        Assert.DoesNotContain("s3cr3t", output);
        Assert.DoesNotContain("abc123", output);
        Assert.DoesNotContain("dXNlcjpwYXNz", output);
        Assert.DoesNotContain("X-Amz-Signature=xyz", output);
        Assert.Contains("[REDACTED_JWT]", output);
        Assert.Contains("Authorization: [REDACTED]", output);
        Assert.Contains("https://[REDACTED]@", output);
        Assert.Contains("x=1", output);
        Assert.Contains("example.com", output);
    }

    [Fact]
    public void Redact_IsIdempotentAndNeverThrows()
    {
        Assert.Equal(string.Empty, _redactor.Redact(null));
        Assert.Equal(string.Empty, _redactor.Redact(""));
        var once = _redactor.Redact("Cookie: session=abc; X-Api-Key: key123");
        Assert.Equal(once, _redactor.Redact(once));
        Assert.Equal(string.Empty, _redactor.RedactUri(null));
        Assert.Contains("example.com", _redactor.RedactUri(new Uri("https://example.com/a?token=xyz")));
    }

    [Fact]
    public void Redact_Pathological50Kib_FinishesUnder100Ms()
    {
        var input = new string('a', 50 * 1024) + "?token=" + new string('b', 1024);
        var sw = Stopwatch.StartNew();
        var output = _redactor.Redact(input);
        sw.Stop();
        Assert.Contains("[REDACTED]", output);
        Assert.True(sw.ElapsedMilliseconds < 100, $"Redaction took {sw.ElapsedMilliseconds} ms.");
    }
}
