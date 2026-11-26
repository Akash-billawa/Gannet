using System.Net;
using System.Net.Sockets;
using System.Security.Authentication;
using ReaDM.Core.Errors;
using ReaDM.Core.Networking;
using ReaDM.Core.Persistence;
using Xunit;

namespace ReaDM.Core.Tests.Errors;

public class ErrorCatalogTests
{
    private static readonly string[] BannedJargon =
    {
        "socket", "ipc", "journal", "worker", "stacktrace", "hresult", "exception", "mutex", "semaphore"
    };

    [Fact]
    public void All15Scenarios_HavePlainEnglishTextAndCanonicalActions()
    {
        for (var i = 1; i <= 15; i++)
        {
            var d = ErrorCatalog.Get((ReaDmErrorCode)i);
            Assert.Equal((ReaDmErrorCode)i, d.Code);
            Assert.False(string.IsNullOrWhiteSpace(d.Title));
            Assert.False(string.IsNullOrWhiteSpace(d.Message));
            Assert.False(string.IsNullOrWhiteSpace(d.PrimaryActionLabel));
            foreach (var jargon in BannedJargon)
            {
                Assert.DoesNotContain(jargon, d.Title, StringComparison.OrdinalIgnoreCase);
                Assert.DoesNotContain(jargon, d.Message, StringComparison.OrdinalIgnoreCase);
            }
        }
    }

    [Fact]
    public void Classifier_MapsStatusCodesAndExceptionsDeterministically()
    {
        Assert.Equal(ReaDmErrorCode.ErrAccessDenied, ErrorCatalog.Classify(new Exception(), HttpStatusCode.Forbidden));
        Assert.Equal(ReaDmErrorCode.ErrAuthExpired, ErrorCatalog.Classify(new Exception(), HttpStatusCode.Unauthorized));
        Assert.Equal(ReaDmErrorCode.ErrAuthExpired, ErrorCatalog.Classify(new Exception(), (HttpStatusCode)407));
        Assert.Equal(ReaDmErrorCode.ErrServerUnavailable, ErrorCatalog.Classify(new Exception(), HttpStatusCode.ServiceUnavailable));
        Assert.Equal(ReaDmErrorCode.ErrInvalidUrl, ErrorCatalog.Classify(new Exception(), HttpStatusCode.NotFound));
        Assert.Equal(ReaDmErrorCode.ErrDiskFull, ErrorCatalog.Classify(new IOException("x", unchecked((int)0x80070070))));
        Assert.Equal(ReaDmErrorCode.ErrDiskFull, ErrorCatalog.Classify(new IOException("x", unchecked((int)0x80070027))));
        Assert.Equal(ReaDmErrorCode.ErrInsufficientPermissions, ErrorCatalog.Classify(new UnauthorizedAccessException()));
        Assert.Equal(ReaDmErrorCode.ErrTlsValidationFailed, ErrorCatalog.Classify(new AuthenticationException()));
        Assert.Equal(ReaDmErrorCode.ErrStallTimeout, ErrorCatalog.Classify(new DownloadStallTimeoutException()));
        Assert.Equal(ReaDmErrorCode.ErrNetworkDisconnected, ErrorCatalog.Classify(new SocketException()));
        Assert.Equal(ReaDmErrorCode.ErrDiskFull, ErrorCatalog.Classify(new PersistenceDiskFullException("full", new IOException())));
    }
}
