using System;
using Gannet.Core.Settings;

namespace Gannet.Core.Caps;

// TASK 0.81 (C1): HARD contributor — the user's explicit global caps from F7.
public sealed class UserExplicitCapProvider : ICapContributorProvider
{
    private readonly SettingsStore _store;
    public string SourceId => "user-explicit";
    public ContributorPriorityClass PriorityClass => ContributorPriorityClass.HARD;
    public event EventHandler<CapContributor?>? ContributionChanged;

    public UserExplicitCapProvider(SettingsStore store) { _store = store; }

    public CapContributor? GetCurrentContribution()
    {
        long Read(string key)
        {
            var raw = _store.GetGlobal(key)?.Value;
            return long.TryParse(raw, out var v) ? v : 0;
        }
        return new CapContributor(SourceId, PriorityClass,
            Read("max-overall-download-limit"), Read("max-overall-upload-limit"),
            (int)Read("max-concurrent-downloads"), DateTimeOffset.UtcNow, null, "user explicit caps");
    }

    public void NotifyChanged() => ContributionChanged?.Invoke(this, GetCurrentContribution());
}
