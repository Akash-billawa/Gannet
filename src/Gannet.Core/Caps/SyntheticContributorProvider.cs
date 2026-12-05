using System;

namespace Gannet.Core.Caps;

// TASK 0.81 (C1): test API. A test registers a synthetic provider, emits a
// contribution, and observes the resolver's composition (§P-81-07).
public sealed class SyntheticContributorProvider : ICapContributorProvider
{
    private CapContributor? _current;
    public string SourceId { get; }
    public ContributorPriorityClass PriorityClass { get; }
    public event EventHandler<CapContributor?>? ContributionChanged;

    public SyntheticContributorProvider(string sourceId, ContributorPriorityClass priority)
    { SourceId = sourceId; PriorityClass = priority; }

    public CapContributor? GetCurrentContribution() => _current;

    public void Emit(long download, long upload, int concurrent, DateTimeOffset? now = null,
        DateTimeOffset? expiresAt = null, string reason = "synthetic")
    {
        _current = new CapContributor(SourceId, PriorityClass, download, upload, concurrent,
            now ?? DateTimeOffset.UtcNow, expiresAt, reason);
        ContributionChanged?.Invoke(this, _current);
    }

    public void Clear()
    {
        _current = null;
        ContributionChanged?.Invoke(this, null);
    }
}
