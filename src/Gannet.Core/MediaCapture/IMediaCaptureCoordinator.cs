using Gannet.Core.Security;

namespace Gannet.Core.MediaCapture;

public interface IMediaCaptureCoordinator
{
    Task<MediaInspectionResult> InspectAsync(Uri sourceUri,
        UrlSourceKind sourceKind = UrlSourceKind.BrowserCaptured, CancellationToken ct = default);

    Task<MediaDownloadResult> DownloadAsync(MediaDownloadRequest request,
        IProgress<MediaProgressEvent>? progress = null, CancellationToken ct = default);
}
