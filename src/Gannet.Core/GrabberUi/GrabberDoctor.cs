using System.Collections.Generic;

namespace Gannet.Core.GrabberUi;

public sealed record GrabberDoctorCase(
    string Id, string Test, string ConfidenceBasis, string AutonomyDefault, string Summary);

// TASK 0.94 (F22, §8 / R-94-38): Doctor cases with test / confidence / autonomy.
public static class GrabberDoctor
{
    public static readonly IReadOnlyList<GrabberDoctorCase> Cases = new[]
    {
        new GrabberDoctorCase("scope_exhausted",
            "Depth/breadth scope exhausted with no more in-scope URLs", "crawler result counters", "AdviseOnly",
            "Crawl ends with grabber.scope_exhausted; no new polling loop continues it."),
        new GrabberDoctorCase("download_failed",
            "A discovered media download failed in the existing pipeline", "pipeline result", "AskFirst",
            "No new download path is invoked; failure reported, crawl continues within scope."),
        new GrabberDoctorCase("robots_disallow",
            "robots.txt disallows the seed or a candidate path", "GrabberCrawler RobotsAllowedAsync", "AdviseOnly",
            "Disallowed paths are not crawled; never rendered as in-progress."),
        new GrabberDoctorCase("crawler_disabled_while_expected",
            "MasterEnabled=false with persisted config", "config flag + store", "AskFirst",
            "Crawler inert; existing behavior applies by design."),
        new GrabberDoctorCase("newer_store_version",
            "Store Version > supported", "version field", "AskFirst",
            "Newer version not understood; crawler inert.")
    };
}
