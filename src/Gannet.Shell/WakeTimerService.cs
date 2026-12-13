using System.Runtime.InteropServices;

namespace Gannet.Shell;

// Thin wrapper around a kernel waitable timer. fResume=true asks Windows to
// wake the machine from sleep/hibernate at the due time, which is how a
// scheduled queue can start with the PC asleep.
internal sealed class WakeTimerService : IDisposable
{
    private const uint CreateWaitableTimerManualReset = 0x00000001;
    private const uint TimerAllAccess = 0x1F0003;

    private IntPtr _handle;

    public bool Schedule(DateTime localWhen)
    {
        Cancel();
        _handle = CreateWaitableTimerEx(IntPtr.Zero, null, CreateWaitableTimerManualReset, TimerAllAccess);
        if (_handle == IntPtr.Zero) return false;
        var due = localWhen.ToUniversalTime().ToFileTimeUtc();
        if (!SetWaitableTimer(_handle, ref due, 0, IntPtr.Zero, IntPtr.Zero, true))
        {
            Cancel();
            return false;
        }
        return true;
    }

    public void Cancel()
    {
        if (_handle == IntPtr.Zero) return;
        CloseHandle(_handle);
        _handle = IntPtr.Zero;
    }

    public void Dispose() => Cancel();

    [DllImport("kernel32.dll", SetLastError = true, CharSet = CharSet.Unicode)]
    private static extern IntPtr CreateWaitableTimerEx(
        IntPtr timerAttributes,
        string? timerName,
        uint flags,
        uint desiredAccess);

    [DllImport("kernel32.dll", SetLastError = true)]
    private static extern bool SetWaitableTimer(
        IntPtr timerHandle,
        ref long dueTime,
        int period,
        IntPtr completionRoutine,
        IntPtr argToCompletionRoutine,
        bool resume);

    [DllImport("kernel32.dll", SetLastError = true)]
    private static extern bool CloseHandle(IntPtr handle);
}
