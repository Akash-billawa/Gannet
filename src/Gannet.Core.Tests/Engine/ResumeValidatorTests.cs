using System.Net;
using Gannet.Core.Engine;
using Xunit;

namespace Gannet.Core.Tests.EngineTests;

public class ResumeValidatorTests
{
    [Fact]
    public void BuildResumeHeaders_SendsStrongETagButNeverWeakETag()
    {
        var strong = ResumeValidator.BuildResumeHeaders(100, 999, "\"abc\"", "Mon, 01 Jan 2024 00:00:00 GMT");
        Assert.Equal("bytes=100-999", strong.Range);
        Assert.Equal("\"abc\"", strong.IfRange);

        var weak = ResumeValidator.BuildResumeHeaders(100, null, "W/\"abc\"", "Mon, 01 Jan 2024 00:00:00 GMT");
        Assert.Equal("bytes=100-", weak.Range);
        Assert.Equal("Mon, 01 Jan 2024 00:00:00 GMT", weak.IfRange);
    }

    [Fact]
    public void Validate_206WithMatchingContentRangeAndETag_IsValid()
    {
        var outcome = ResumeValidator.Validate(HttpStatusCode.PartialContent, "bytes 100-999/1000",
            "\"abc\"", 100, 1000, "\"abc\"");
        Assert.Equal(ResumeValidationOutcome.ValidPartialResume, outcome);
    }

    [Fact]
    public void Validate_200AndChangedETag_RequireCleanRestart()
    {
        Assert.Equal(ResumeValidationOutcome.RestartFromBeginningRequired,
            ResumeValidator.Validate(HttpStatusCode.OK, null, null, 100, 1000));
        Assert.Equal(ResumeValidationOutcome.RestartFromBeginningRequired,
            ResumeValidator.Validate(HttpStatusCode.PartialContent, "bytes 100-999/1000",
                "\"changed\"", 100, 1000, "\"abc\""));
    }

    [Fact]
    public void Validate_416AndMismatchedContentRange_AreRejected()
    {
        Assert.Equal(ResumeValidationOutcome.RangeNotSatisfiable,
            ResumeValidator.Validate(HttpStatusCode.RequestedRangeNotSatisfiable, null, null, 100, 1000));
        Assert.Equal(ResumeValidationOutcome.InvalidServerResponse,
            ResumeValidator.Validate(HttpStatusCode.PartialContent, "bytes 200-999/1000", null, 100, 1000));
        Assert.Equal(ResumeValidationOutcome.InvalidServerResponse,
            ResumeValidator.Validate(HttpStatusCode.PartialContent, "garbage", null, 100, 1000));
    }
}
