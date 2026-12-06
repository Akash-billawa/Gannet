using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Globalization;
using System.IO;

namespace Gannet.Shell;

// Orphan engine process cleanup. Gannet owns one shared aria2 process and
// kills it on graceful exit. A hard termination leaves the engine running
// (it still serves the jobs in the session file). On the NEXT startup, with
// the single-instance mutex held, a stale pid record may authorise us to
// stop that orphan - no arbitrary aria2 is ever touched.
internal static class EngineOrphanCleanup
{
    private const string LogFileName = "engine-orphan-log.txt";

    // Kills verified orphans recorded by previous sessions, then clears stale
    // records. Never throws; never terminates unverified processes.
    // <paramref name="protectedPids"/>: pids of engines this instance has
    // already spawned (e.g. the other slot) - their records are never touched.
    public static void Cleanup(string bundledExePath, string sessionsDirectory, IReadOnlyCollection<int>? protectedPids = null)
    {
        try
        {
            Directory.CreateDirectory(sessionsDirectory);
            foreach (var record in Directory.EnumerateFiles(sessionsDirectory, "engine-*.pid"))
            {
                try { ProcessRecord(record, bundledExePath, sessionsDirectory, protectedPids); }
                catch { /* leave record for manual inspection */ }
            }
        }
        catch { /* never block startup on cleanup */ }
    }

    public static string? WriteRecord(string sessionsDirectory, int pid, DateTime creationUtc)
    {
        try
        {
            Directory.CreateDirectory(sessionsDirectory);
            var path = Path.Combine(sessionsDirectory,
                Gannet.Core.Engine.EngineProcessTrust.RecordName(pid, creationUtc.Ticks));
            File.WriteAllText(path, $"{pid}|{creationUtc.Ticks}");
            return path;
        }
        catch { return null; }
    }

    public static void DeleteRecord(string? path)
    {
        if (string.IsNullOrWhiteSpace(path)) return;
        try { File.Delete(path); } catch { }
    }

    private static void ProcessRecord(string record, string bundledExePath, string sessionsDirectory,
        IReadOnlyCollection<int>? protectedPids = null)
    {
        if (!Gannet.Core.Engine.EngineProcessTrust.TryParseRecord(File.ReadAllText(record), out var pid, out var ticks))
        {
            Log(sessionsDirectory, $"unparsable record {Path.GetFileName(record)}");
            TryDelete(record);
            return;
        }
        if (protectedPids is not null && protectedPids.Contains(pid))
        {
            Log(sessionsDirectory, $"skipped own managed engine pid={pid}");
            return;
        }

        Process? proc = null;
        string? image = null;
        DateTime? actualStart = null;
        try
        {
            proc = Process.GetProcessById(pid);
            try { image = proc.MainModule?.FileName; } catch { image = null; }
            try { actualStart = proc.StartTime.ToUniversalTime(); } catch { actualStart = null; }
        }
        catch (ArgumentException)
        {
            Log(sessionsDirectory, $"stale record (no such process) {Path.GetFileName(record)}");
            TryDelete(record);
            proc?.Dispose();
            return;
        }
        catch { proc?.Dispose(); return; }

        using (proc)
        {
            var decision = Gannet.Core.Engine.EngineProcessTrust.Decide(
                bundledExePath, image, ticks, actualStart?.Ticks ?? -1);
            if (decision == Gannet.Core.Engine.EngineProcessTrust.Decision.VerifiedOrphan)
            {
                Log(sessionsDirectory, $"killing orphan pid={pid} (image={image})");
                try { proc.Kill(entireProcessTree: false); } catch (Exception ex) { Log(sessionsDirectory, $"kill failed pid={pid}: {ex.GetType().Name}"); }
                TryDelete(record);
                return;
            }
            // Not verified: leave the process AND the record. Never guess.
            Log(sessionsDirectory, $"not ours pid={pid} image={image ?? "<unreadable>"} - left alone");
        }
    }

    private static void Log(string dir, string line)
    {
        ShellDiagnosticLog.Default.Append(Path.Combine(dir, LogFileName),
            $"{DateTime.Now:yyyy-MM-dd HH:mm:ss.fff} {line}{Environment.NewLine}");
    }

    private static void TryDelete(string path)
    {
        try { File.Delete(path); } catch { }
    }
}
