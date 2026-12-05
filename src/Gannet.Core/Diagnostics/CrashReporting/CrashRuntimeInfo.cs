using System.Diagnostics;

namespace Gannet.Core.Diagnostics.CrashReporting;

/// <summary>
/// Best-effort process facts that are safe to read from a crash handler. Every
/// operation is individually guarded; missing data is omitted, not guessed.
/// </summary>
public static class CrashRuntimeInfo
{
    public static List<CrashModule> CollectModules(int maxModules = 300)
    {
        var modules = new List<CrashModule>();
        try
        {
            using var process = Process.GetCurrentProcess();
            foreach (ProcessModule module in process.Modules)
            {
                if (modules.Count >= maxModules) break;
                try
                {
                    modules.Add(new CrashModule
                    {
                        Name = module.ModuleName,
                        Version = module.FileVersionInfo?.FileVersion is { Length: > 0 } version
                            ? version
                            : "unavailable",
                        Path = CrashRedactor.RedactPath(module.FileName)
                    });
                }
                catch
                {
                }
            }
        }
        catch
        {
        }
        return modules;
    }

    public static List<CrashThread> CollectThreads(int uiThreadId, int maxThreads = 64)
    {
        var threads = new List<CrashThread>();
        try
        {
            using var process = Process.GetCurrentProcess();
            foreach (ProcessThread thread in process.Threads)
            {
                if (threads.Count >= maxThreads) break;
                try
                {
                    var state = thread.ThreadState.ToString();
                    var wait = thread.WaitReason.ToString();
                    threads.Add(new CrashThread
                    {
                        Id = thread.Id,
                        Name = "unavailable",
                        State = $"{state}; wait reason: {wait}",
                        IsUi = thread.Id == uiThreadId,
                        Stack = new List<string>()
                    });
                }
                catch
                {
                }
            }
        }
        catch
        {
        }
        return threads;
    }
}
