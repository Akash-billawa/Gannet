using System.Net;
using System.Net.Sockets;
using System.Security.Authentication;
using Gannet.Core.Errors;
using Gannet.Core.Networking;
using Gannet.Core.Persistence;
using Xunit;

namespace Gannet.Core.Tests.Errors;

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
            var d = ErrorCatalog.Get((GannetErrorCode)i);
            Assert.Equal((GannetErrorCode)i, d.Code);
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
        Assert.Equal(GannetErrorCode.ErrAccessDenied, ErrorCatalog.Classify(new Exception(), HttpStatusCode.Forbidden));
        Assert.Equal(GannetErrorCode.ErrAuthExpired, ErrorCatalog.Classify(new Exception(), HttpStatusCode.Unauthorized));
        Assert.Equal(GannetErrorCode.ErrAuthExpired, ErrorCatalog.Classify(new Exception(), (HttpStatusCode)407));
        Assert.Equal(GannetErrorCode.ErrServerUnavailable, ErrorCatalog.Classify(new Exception(), HttpStatusCode.ServiceUnavailable));
        Assert.Equal(GannetErrorCode.ErrInvalidUrl, ErrorCatalog.Classify(new Exception(), HttpStatusCode.NotFound));
        Assert.Equal(GannetErrorCode.ErrDiskFull, ErrorCatalog.Classify(new IOException("x", unchecked((int)0x80070070))));
        Assert.Equal(GannetErrorCode.ErrDiskFull, ErrorCatalog.Classify(new IOException("x", unchecked((int)0x80070027))));
        Assert.Equal(GannetErrorCode.ErrInsufficientPermissions, ErrorCatalog.Classify(new UnauthorizedAccessException()));
        Assert.Equal(GannetErrorCode.ErrTlsValidationFailed, ErrorCatalog.Classify(new AuthenticationException()));
        Assert.Equal(GannetErrorCode.ErrStallTimeout, ErrorCatalog.Classify(new DownloadStallTimeoutException()));
        Assert.Equal(GannetErrorCode.ErrNetworkDisconnected, ErrorCatalog.Classify(new SocketException()));
        Assert.Equal(GannetErrorCode.ErrDiskFull, ErrorCatalog.Classify(new PersistenceDiskFullException("full", new IOException())));
    }
}
