using System;
using System.Collections.Generic;
using System.Linq;
using Gannet.Core.Journal;

namespace Gannet.Core.Caps;

// TASK 0.81 (C1): min-of-constraints resolver for the three GLOBAL caps.
// HARD 0 = no ceiling; MEDIUM/SOFT 0 = no contribution; -j floors at 1 and
// falls back to the engine current/default when unconstrained.
public sealed class CapResolver
{
    // The three global caps composed by C1; F9 skips direct apply for these.
    public static readonly System.Collections.Generic.IReadOnlySet<string> GlobalCapOptions =
        new System.Collections.Generic.HashSet<string>(StringComparer.Ordinal)
        {
            "max-overall-upload-limit", "max-overall-download-limit", "max-concurrent-downloads"
        };

    private readonly object _gate = new();
    private readonly List<ICapContributorProvider> _providers = new();
    private readonly TorrentJournal? _journal;
    private readonly long _defaultMaxConcurrent;

    public event EventHandler<EffectiveCaps>? EffectiveCapsChanged;

    public CapResolver(TorrentJournal? journal = null, long defaultMaxConcurrent = 5)
    { _journal = journal; _defaultMaxConcurrent = defaultMaxConcurrent; }

    public void Register(ICapContributorProvider provider)
    {
        lock (_gate) { if (!_providers.Contains(provider)) _providers.Add(provider); }
        _journal?.Append(JournalEvent.Create("caps.contributor_registered",
            evidence: new { source_id = provider.SourceId, priority = provider.PriorityClass.ToString() }));
        provider.ContributionChanged += OnProviderChanged;
    }

    public void Unregister(ICapContributorProvider provider)
    {
        provider.ContributionChanged -= OnProviderChanged;
        lock (_gate) { _providers.Remove(provider); }
        _journal?.Append(JournalEvent.Create("caps.contributor_unregistered",
            evidence: new { source_id = provider.SourceId }));
    }

    private void OnProviderChanged(object? sender, CapContributor? e) => RaiseIfChanged();

    public void RaiseIfChanged()
    {
        var effective = GetEffectiveCaps();
        EffectiveCapsChanged?.Invoke(this, effective);
        _journal?.Append(JournalEvent.Create("caps.computed", evidence: new
        {
            upload = effective.MaxOverallUploadLimit.Value,
            download = effective.MaxOverallDownloadLimit.Value,
            concurrent = effective.MaxConcurrentDownloads.Value,
            binding_upload = effective.MaxOverallUploadLimit.BindingSources,
            binding_download = effective.MaxOverallDownloadLimit.BindingSources,
            binding_concurrent = effective.MaxConcurrentDownloads.BindingSources
        }));
    }

    private IReadOnlyList<CapContributor> Snapshot(bool isMaxConcurrent, DateTimeOffset now)
    {
        lock (_gate)
        {
            return _providers
                .Select(p => p.GetCurrentContribution())
                .Where(c => c is not null && (c.ExpiresAt is null || c.ExpiresAt >= now))
                .Select(c => c! with { ReasonString = ContributorReasonSanitizer.Sanitize(c!.ReasonString) })
                .ToList();
        }
    }

    public System.Collections.Generic.IReadOnlyList<CapContributor> GetContributions()
        => Snapshot(false, DateTimeOffset.UtcNow);

    public EffectiveCaps GetEffectiveCaps() => GetEffectiveCaps(DateTimeOffset.UtcNow);

    public EffectiveCaps GetEffectiveCaps(DateTimeOffset now)
    {
        var upload = ResolveRate(Snapshot(false, now), c => c.MaxOverallUploadLimit, false, now);
        var download = ResolveRate(Snapshot(false, now), c => c.MaxOverallDownloadLimit, false, now);
        var concurrent = ResolveConcurrent(Snapshot(true, now), now);
        return new EffectiveCaps(upload, download, concurrent);
    }

    private static long MinPositive(IEnumerable<long> values)
    {
        var positives = values.Where(v => v > 0).ToList();
        return positives.Count == 0 ? 0 : positives.Min();
    }

    private EffectiveCapValue ResolveRate(IReadOnlyList<CapContributor> contributors,
        Func<CapContributor, long> selector, bool isMaxConcurrent, DateTimeOffset now)
    {
        var hard = contributors.Where(c => c.PriorityClass == ContributorPriorityClass.HARD)
            .Select(selector).DefaultIfEmpty(0).Max(); // HARD ceiling: if multiple, the tightest >0
        var mediumMin = MinPositive(contributors.Where(c => c.PriorityClass == ContributorPriorityClass.MEDIUM).Select(selector));
        var softMin = MinPositive(contributors.Where(c => c.PriorityClass == ContributorPriorityClass.SOFT).Select(selector));
        var combined = mediumMin == 0 && softMin == 0 ? 0
            : mediumMin == 0 ? softMin
            : softMin == 0 ? mediumMin
            : Math.Min(mediumMin, softMin);

        long final = hard > 0 ? (combined == 0 ? hard : Math.Min(combined, hard)) : combined;

        var binding = contributors
            .Where(c => selector(c) == final && selector(c) > 0)
            .OrderBy(c => c.PriorityClass).ThenBy(c => c.Timestamp)
            .Select(c => c.SourceId).ToArray();
        if (final == 0 && hard == 0)
            binding = Array.Empty<string>();
        var bindingSource = binding.Length == 0 ? "" : binding[0];
        return new EffectiveCapValue(final, binding, bindingSource);
    }

    private EffectiveCapValue ResolveConcurrent(IReadOnlyList<CapContributor> contributors, DateTimeOffset now)
    {
        foreach (var c in contributors.Where(c => c.PriorityClass == ContributorPriorityClass.SOFT
                 && c.SourceId.Contains("latency", StringComparison.OrdinalIgnoreCase)
                 && c.MaxConcurrentDownloads > 0))
            _journal?.Append(JournalEvent.Create("caps.ignored_contributor",
                evidence: new { source_id = c.SourceId, option = "max-concurrent-downloads" }));

        var hard = contributors.Where(c => c.PriorityClass == ContributorPriorityClass.HARD)
            .Select(c => c.MaxConcurrentDownloads).DefaultIfEmpty(0).Max();
        // For -j, 0 means "no contribution"; a negative value still reaches the
        // floor rule (final < 1 → 1) per §2.4 step 4.
        var concurrentCandidates = contributors.Where(c => c.PriorityClass != ContributorPriorityClass.HARD
                 && !c.SourceId.Contains("latency", StringComparison.OrdinalIgnoreCase))
            .Select(c => (long)c.MaxConcurrentDownloads).Where(v => v != 0).ToList();
        var combined = concurrentCandidates.Count == 0 ? 0 : concurrentCandidates.Min();

        long final = hard > 0 ? (combined == 0 ? hard : Math.Min(combined, hard)) : combined;
        if (final == 0) final = _defaultMaxConcurrent;
        if (final < 1) final = 1;

        var binding = contributors.Where(c => c.MaxConcurrentDownloads == final && c.MaxConcurrentDownloads > 0
                 && !c.SourceId.Contains("latency", StringComparison.OrdinalIgnoreCase))
            .OrderBy(c => c.PriorityClass).ThenBy(c => c.Timestamp)
            .Select(c => c.SourceId).ToArray();
        // TASK 0.84 (F25 / DP-10, DP-14): populate the singular binding attribution
        // for -j exactly as ResolveRate does. Leaving it empty made the binding
        // source unobservable for the C1 concurrent cap (latent since 0.81).
        var bindingSource = binding.Length == 0 ? "" : binding[0];
        return new EffectiveCapValue(final, binding, bindingSource);
    }
}
