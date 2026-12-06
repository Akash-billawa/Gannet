using System;

namespace Gannet.Core.Caps;

// TASK 0.81 (C1): provider contract. A provider emits a complete CapContributor
// snapshot; the resolver composes across all registered providers.
public interface ICapContributorProvider
{
    string SourceId { get; }
    ContributorPriorityClass PriorityClass { get; }
    CapContributor? GetCurrentContribution();
    event EventHandler<CapContributor?>? ContributionChanged;
}
