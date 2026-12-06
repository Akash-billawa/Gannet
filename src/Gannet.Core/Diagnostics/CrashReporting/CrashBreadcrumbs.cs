namespace Gannet.Core.Diagnostics.CrashReporting;

/// <summary>
/// Small, bounded, thread-safe trail of what the user and app were doing. It
/// intentionally stores no exception objects or app state, so reading it from a
/// crash handler cannot walk broken object graphs.
/// </summary>
public sealed class CrashBreadcrumbBuffer
{
    public const int DefaultCapacity = 50;
    private readonly object _gate = new();
    private readonly Queue<CrashBreadcrumb> _items = new();
    private readonly int _capacity;

    public CrashBreadcrumbBuffer(int capacity = DefaultCapacity)
    {
        _capacity = Math.Clamp(capacity, 1, 500);
    }

    public void Add(string category, string message)
    {
        if (string.IsNullOrWhiteSpace(message)) return;
        var safeCategory = string.IsNullOrWhiteSpace(category) ? "app" : category.Trim();
        var safeMessage = CrashRedactor.Redact(message.Trim());
        if (safeMessage.Length > 400) safeMessage = safeMessage[..400] + "...";
        if (safeCategory.Length > 40) safeCategory = safeCategory[..40];

        lock (_gate)
        {
            _items.Enqueue(new CrashBreadcrumb
            {
                At = DateTimeOffset.UtcNow,
                Category = safeCategory,
                Message = safeMessage
            });
            while (_items.Count > _capacity) _items.Dequeue();
        }
    }

    public IReadOnlyList<CrashBreadcrumb> Snapshot()
    {
        lock (_gate) return _items.ToArray();
    }

    // Rehydrates an entry that already has a timestamp (e.g. loaded from the
    // journal) without stamping it as "now".
    internal void AddExisting(CrashBreadcrumb crumb)
    {
        if (crumb is null || string.IsNullOrWhiteSpace(crumb.Message)) return;
        var safeCategory = string.IsNullOrWhiteSpace(crumb.Category) ? "app" : crumb.Category.Trim();
        var safeMessage = CrashRedactor.Redact(crumb.Message.Trim());
        if (safeMessage.Length > 400) safeMessage = safeMessage[..400] + "...";
        if (safeCategory.Length > 40) safeCategory = safeCategory[..40];

        lock (_gate)
        {
            _items.Enqueue(new CrashBreadcrumb
            {
                At = crumb.At == default ? DateTimeOffset.UtcNow : crumb.At,
                Category = safeCategory,
                Message = safeMessage
            });
            while (_items.Count > _capacity) _items.Dequeue();
        }
    }

    public void Clear()
    {
        lock (_gate) _items.Clear();
    }
}

public static class CrashBreadcrumbs
{
    public static CrashBreadcrumbBuffer Default { get; } = new();
}
