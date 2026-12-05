namespace Gannet.Core.Engine;

// Windows reports a lock held by another handle as ERROR_SHARING_VIOLATION (32)
// or ERROR_LOCK_VIOLATION (33) wrapped in an IOException. A virus scanner, the
// search indexer, an Explorer preview or a VM player routinely holds a file
// for a moment after it appears or grows, so a transfer has to wait that out
// instead of failing the whole task. A lock that is genuinely long-lived still
// surfaces the original error once the retry window is spent.
public static class FileAccessRetry
{
    private const int SharingViolation = 32;
    private const int LockViolation = 33;
    private const int MaxAttempts = 11;

    public static bool IsTransientLock(Exception ex)
        => ex is IOException io && (io.HResult & 0xFFFF) is SharingViolation or LockViolation;

    public static FileStream Open(string path, FileMode mode, FileAccess access, FileShare share,
        int bufferSize = 4096, FileOptions options = FileOptions.None, CancellationToken ct = default)
    {
        var delay = 50;
        for (var attempt = 1; ; attempt++)
        {
            try
            {
                return new FileStream(path, mode, access, share, bufferSize, options);
            }
            catch (IOException ex) when (IsTransientLock(ex) && attempt < MaxAttempts)
            {
                Wait(delay, ct);
                delay = Math.Min(delay * 2, 1000);
            }
        }
    }

    private static void Wait(int delayMs, CancellationToken ct)
    {
        if (!ct.CanBeCanceled)
        {
            Thread.Sleep(delayMs);
            return;
        }
        ct.WaitHandle.WaitOne(delayMs);
        ct.ThrowIfCancellationRequested();
    }
}
