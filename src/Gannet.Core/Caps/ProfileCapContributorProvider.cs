using System;
using Gannet.Core.Settings;

namespace Gannet.Core.Caps;

// TASK 0.81 (C1 / R3): F9 registers as a MEDIUM contributor via this provider.
public sealed class ProfileCapContributorProvider : ICapContributorProvider
{
    private readonly ProfileService _profiles;
    public string SourceId => "profile-active";
    public ContributorPriorityClass PriorityClass => ContributorPriorityClass.MEDIUM;
    public event EventHandler<CapContributor?>? ContributionChanged;

    public ProfileCapContributorProvider(ProfileService profiles) { _profiles = profiles; }

    public CapContributor? GetCurrentContribution() => _profiles.GetActiveCaps(DateTimeOffset.UtcNow);
    public void NotifyChanged() => ContributionChanged?.Invoke(this, GetCurrentContribution());
}
