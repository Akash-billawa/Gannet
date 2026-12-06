namespace Gannet.Core.Queues;

/// <summary>WP-4.1 global slot governor; sum across ALL queues never exceeds 10.</summary>
public sealed class GlobalConcurrencyGovernor
{
    private readonly SemaphoreSlim _slots;
    private int _active;

    public GlobalConcurrencyGovernor(int? maxGlobalConcurrent = null)
    {
        MaxGlobalConcurrent = Math.Clamp(maxGlobalConcurrent ?? Security.ResourceLimitsPolicy.Default.MaxGlobalConcurrentDownloads,
            1, Security.ResourceLimitsPolicy.Default.MaxGlobalConcurrentDownloads);
        _slots = new SemaphoreSlim(MaxGlobalConcurrent, MaxGlobalConcurrent);
    }

    public int MaxGlobalConcurrent { get; }
    public int ActiveCount => Volatile.Read(ref _active);

    public async ValueTask<IAsyncDisposable> AcquireSlotAsync(CancellationToken ct = default)
    {
        await _slots.WaitAsync(ct).ConfigureAwait(false);
        Interlocked.Increment(ref _active);
        return new Lease(this);
    }

    public bool TryAcquireSlot(out IAsyncDisposable? lease)
    {
        if (!_slots.Wait(0)) { lease = null; return false; }
        Interlocked.Increment(ref _active);
        lease = new Lease(this);
        return true;
    }

    private void Release()
    {
        Interlocked.Decrement(ref _active);
        _slots.Release();
    }

    private sealed class Lease : IAsyncDisposable
    {
        private readonly GlobalConcurrencyGovernor _owner;
        private int _released;
        public Lease(GlobalConcurrencyGovernor owner) => _owner = owner;
        public ValueTask DisposeAsync()
        {
            if (Interlocked.Exchange(ref _released, 1) == 0) _owner.Release();
            return ValueTask.CompletedTask;
        }
    }
}
