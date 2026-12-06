using System;
using System.Collections.Generic;
using System.Linq;
using Gannet.Core.Caps;

namespace Gannet.Core.Rules;

// TASK 0.83 (F18, §4, R-83-39..46): one MEDIUM C1 contributor id "rules.f18".
// Value-change-only emission; ExpiresAt = null (condition-scoped, not window-scoped);
// ordered first-non-zero fall-through across global-cap rules (mirrors 0.82 §2.3).
// Zero direct engine/Gate/RPC calls — effects flow through the C1 chain (B9).
public sealed class RulesContributor : ICapContributorProvider
{
    public const string SourceIdValue = "rules.f18";
    private readonly object _gate = new();
    private CapContributor? _current;

    public string SourceId => SourceIdValue;
    public ContributorPriorityClass PriorityClass => ContributorPriorityClass.MEDIUM;
    public event EventHandler<CapContributor?>? ContributionChanged;

    public CapContributor? GetCurrentContribution() => _current;

    public bool IsRegistered { get; private set; }

    public void SetRegistered(bool registered)
    {
        if (IsRegistered == registered) return;
        IsRegistered = registered;
        if (!registered)
        {
            _current = null;
            ContributionChanged?.Invoke(this, null);
        }
    }

    // Publish a composed contribution. Emits ContributionChanged ONLY when the value set
    // changes (R-83-43). Values are raw bytes/integers; 0 means no contribution; options
    // with no contribution are omitted. ExpiresAt is null.
    public bool Publish(IReadOnlyDictionary<string, long> values, DateTimeOffset now, string reason = "rules")
    {
        var upload = values.TryGetValue("max-overall-upload-limit", out var u) && u > 0 ? u : 0;
        var download = values.TryGetValue("max-overall-download-limit", out var d) && d > 0 ? d : 0;
        var concurrent = values.TryGetValue("max-concurrent-downloads", out var c) && c > 0 ? (int)c : 0;

        lock (_gate)
        {
            if (!IsRegistered) return false;
            // §2.7: 0 = no contribution; a fully-zero candidate is "no contribution",
            // so withdraw (if any) and emit nothing. Never publish an all-zero cap set.
            if (upload == 0 && download == 0 && concurrent == 0)
            {
                if (_current is not null)
                {
                    _current = null;
                    ContributionChanged?.Invoke(this, null);
                }
                return false;
            }
            var next = new CapContributor(SourceIdValue, ContributorPriorityClass.MEDIUM,
                download, upload, concurrent, now, null, reason);
            if (SameValues(_current, next)) return false;
            _current = next;
            ContributionChanged?.Invoke(this, next);
            return true;
        }
    }

    public void Withdraw()
    {
        lock (_gate)
        {
            if (_current is null) return;
            _current = null;
            ContributionChanged?.Invoke(this, null);
        }
    }

    private static bool SameValues(CapContributor? a, CapContributor b)
        => a is not null && a.MaxOverallDownloadLimit == b.MaxOverallDownloadLimit
           && a.MaxOverallUploadLimit == b.MaxOverallUploadLimit
           && a.MaxConcurrentDownloads == b.MaxConcurrentDownloads;
}
