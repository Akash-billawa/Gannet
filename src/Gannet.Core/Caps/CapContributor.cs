using System;

namespace Gannet.Core.Caps;

// TASK 0.81 (C1): one contributor's snapshot of the three global caps.
// 0 semantics depend on the priority class — see ContributionSemantics.
public sealed record CapContributor(
    string SourceId,
    ContributorPriorityClass PriorityClass,
    long MaxOverallDownloadLimit,
    long MaxOverallUploadLimit,
    int MaxConcurrentDownloads,
    DateTimeOffset Timestamp,
    DateTimeOffset? ExpiresAt = null,
    string ReasonString = "");
