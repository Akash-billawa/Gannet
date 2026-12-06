namespace Gannet.Core.SiteGrabber;

public interface ISiteGrabberEngine
{
    Task<GrabberPreviewPlan> DiscoverAsync(Uri seedUri, GrabberScopeOptions scope,
        GrabberFilterOptions? filter = null, IProgress<GrabberDiscoveryProgress>? progress = null,
        CancellationToken ct = default);

    Task<GrabberExecutionResult> ExecutePlanAsync(GrabberPreviewPlan plan, GrabberExecutionOptions options,
        IProgress<GrabberExecutionProgress>? progress = null, CancellationToken ct = default);
}
