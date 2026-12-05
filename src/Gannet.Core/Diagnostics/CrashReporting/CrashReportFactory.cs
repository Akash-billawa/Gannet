using System.Diagnostics;
using System.Reflection;
using System.Runtime.InteropServices;

namespace Gannet.Core.Diagnostics.CrashReporting;

public sealed class CrashCaptureContext
{
    public string? CurrentScreen { get; set; }
    public string? Summary { get; set; }
    public string? SyntheticErrorType { get; set; }
    public string? SyntheticErrorMessage { get; set; }
    public string? StackUnavailableNote { get; set; }
    public string? DumpPath { get; set; }
    public int UiThreadId { get; set; }
    public Dictionary<string, string> StateValues { get; set; } = new(StringComparer.OrdinalIgnoreCase);
    public List<CrashBreadcrumb>? Breadcrumbs { get; set; }
    public List<string>? RecentLogs { get; set; }
    public List<CrashThread>? OtherThreads { get; set; }
    public List<CrashModule>? Modules { get; set; }
}

/// <summary>
/// Collects metadata and turns an exception into the ordered report model.
/// Nothing here depends on the UI thread, window objects or live engine state.
/// </summary>
public static class CrashReportFactory
{
    public static CrashReport Create(string kind, Exception? exception, CrashCaptureContext? context = null)
    {
        context ??= new CrashCaptureContext();
        if (!CrashKinds.IsKnown(kind)) kind = CrashKinds.Crash;

        var report = new CrashReport
        {
            ReportId = Guid.NewGuid().ToString("N"),
            Kind = kind,
            CreatedUtc = DateTimeOffset.UtcNow,
            Metadata = CollectMetadata(context.UiThreadId),
            State = new CrashState(),
            DumpPath = string.IsNullOrWhiteSpace(context.DumpPath) ? null : context.DumpPath
        };

        if (exception is not null)
        {
            report.Error = BuildError(exception);
            report.StackTrace = BuildFrames(exception, kind == CrashKinds.Freeze ? "UI" : "Crash");
            report.Summary = string.IsNullOrWhiteSpace(context.Summary)
                ? $"{exception.GetType().Name}: {CrashRedactor.Redact(exception.Message)}"
                : CrashRedactor.Redact(context.Summary);
        }
        else
        {
            report.Summary = CrashRedactor.Redact(context.Summary ?? DefaultSummary(kind));
            if (!string.IsNullOrWhiteSpace(context.SyntheticErrorType))
            {
                report.Error = new CrashError
                {
                    Type = CrashRedactor.Redact(context.SyntheticErrorType),
                    Message = CrashRedactor.Redact(context.SyntheticErrorMessage ?? "unavailable"),
                    CauseChain = "unavailable"
                };
            }

            report.StackTrace.Add(new CrashFrame
            {
                Index = 0,
                Thread = kind == CrashKinds.Freeze ? "UI" : "Crash",
                Method = "unavailable",
                IsApp = false,
                Text = CrashRedactor.Redact(context.StackUnavailableNote ??
                    "unavailable (no managed stack was available for this failure)")
            });
        }

        if (report.Error is not null)
        {
            report.Error.Message = CrashRedactor.Redact(report.Error.Message);
            report.Error.CauseChain = CrashRedactor.Redact(report.Error.CauseChain);
        }

        report.Breadcrumbs = (context.Breadcrumbs ?? CrashBreadcrumbs.Default.Snapshot())
            .TakeLast(50)
            .Select(b => new CrashBreadcrumb
            {
                At = b.At,
                Category = CrashRedactor.Redact(b.Category),
                Message = CrashRedactor.Redact(b.Message)
            })
            .ToList();

        report.RecentLogs = (context.RecentLogs ?? new List<string>())
            .TakeLast(100)
            .Select(CrashRedactor.Redact)
            .ToList();

        report.OtherThreads = context.OtherThreads ?? new List<CrashThread>();
        report.Modules = context.Modules ?? new List<CrashModule>();

        if (string.IsNullOrWhiteSpace(context.CurrentScreen))
            context.StateValues["current screen"] = "unavailable";
        else
            context.StateValues["current screen"] = context.CurrentScreen;
        context.StateValues["report kind"] = kind;
        context.StateValues["ui thread id"] = context.UiThreadId > 0
            ? context.UiThreadId.ToString()
            : "unavailable";
        context.StateValues["process threads"] = SafeThreadCount().ToString();

        report.State.Values = context.StateValues
            .Where(kv => !string.IsNullOrWhiteSpace(kv.Key))
            .ToDictionary(kv => CrashRedactor.Redact(kv.Key), kv => CrashRedactor.Redact(kv.Value),
                StringComparer.OrdinalIgnoreCase);

        report.Fingerprint = CrashFingerprint.Compute(report);
        return report;
    }

    private static string DefaultSummary(string kind) => kind switch
    {
        CrashKinds.Freeze => "The UI thread stopped responding and could not be sampled.",
        CrashKinds.NativeCrash => "An unhandled native exception terminated the process.",
        CrashKinds.AbnormalExit => "The previous session ended without a clean shutdown.",
        CrashKinds.BackgroundCrash => "A background thread raised an unhandled exception.",
        CrashKinds.TaskException => "A background task raised an unobserved exception.",
        _ => "An unhandled exception stopped Gannet."
    };

    private static CrashMetadata CollectMetadata(int uiThreadId)
    {
        var metadata = new CrashMetadata { UiThreadId = uiThreadId };
        try
        {
            var assembly = Assembly.GetEntryAssembly();
            var version = assembly?.GetName().Version;
            metadata.AppVersion = version?.ToString(3) ?? "unavailable";
            var informational = assembly?.GetCustomAttribute<AssemblyInformationalVersionAttribute>()?.InformationalVersion;
            metadata.Build = string.IsNullOrWhiteSpace(informational) ? metadata.AppVersion : informational;
            var commit = assembly?.GetCustomAttributes<AssemblyMetadataAttribute>()
                .FirstOrDefault(a => string.Equals(a.Key, "Commit", StringComparison.OrdinalIgnoreCase))?.Value;
            metadata.Commit = string.IsNullOrWhiteSpace(commit)
                ? Environment.GetEnvironmentVariable("GANNET_COMMIT") ?? "unavailable"
                : commit;
        }
        catch
        {
            // Keep the explicit unavailable defaults.
        }

        try
        {
            metadata.OperatingSystem = RuntimeInformation.OSDescription;
            metadata.Architecture = RuntimeInformation.ProcessArchitecture.ToString();
        }
        catch
        {
        }

        try
        {
            using var process = Process.GetCurrentProcess();
            metadata.ProcessId = process.Id;
            metadata.WorkingSetBytes = process.WorkingSet64;
            metadata.ProcessStartedUtc = process.StartTime.ToUniversalTime();
            metadata.UptimeSeconds = Math.Max(0, (DateTime.UtcNow - process.StartTime.ToUniversalTime()).TotalSeconds);
        }
        catch
        {
        }

        return metadata;
    }

    private static CrashError BuildError(Exception exception)
    {
        var chain = new List<string>();
        for (Exception? current = exception; current is not null; current = current.InnerException)
        {
            chain.Add($"{current.GetType().FullName}: {CrashRedactor.Redact(current.Message)}");
            if (chain.Count >= 8) break;
        }

        return new CrashError
        {
            Type = exception.GetType().FullName ?? exception.GetType().Name,
            Message = CrashRedactor.Redact(exception.Message),
            CauseChain = string.Join(" -> caused by: ", chain.Skip(1)) is { Length: > 0 } cause
                ? cause
                : "unavailable"
        };
    }

    private static List<CrashFrame> BuildFrames(Exception exception, string thread)
    {
        var frames = new List<CrashFrame>();
        try
        {
            var trace = new StackTrace(exception, fNeedFileInfo: true);
            for (var i = 0; i < trace.FrameCount && frames.Count < 100; i++)
            {
                var frame = trace.GetFrame(i);
                if (frame is null) continue;
                var method = frame.GetMethod();
                var declaring = method?.DeclaringType?.FullName;
                var methodName = string.IsNullOrWhiteSpace(declaring)
                    ? method?.Name ?? "unavailable"
                    : declaring + "." + method!.Name;
                var isApp = method?.DeclaringType?.Assembly.GetName().Name?.StartsWith("Gannet",
                    StringComparison.OrdinalIgnoreCase) == true;
                var file = string.IsNullOrWhiteSpace(frame.GetFileName())
                    ? null
                    : CrashRedactor.RedactPath(frame.GetFileName());
                var line = frame.GetFileLineNumber() > 0 ? frame.GetFileLineNumber() : (int?)null;
                var text = (isApp ? "[APP] " : "") + "at " + methodName;
                if (file is not null) text += $" in {file}" + (line is not null ? $":{line}" : "");
                else text += " (file/line unavailable)";

                frames.Add(new CrashFrame
                {
                    Index = frames.Count,
                    Thread = thread,
                    Method = methodName,
                    File = file,
                    Line = line,
                    IsApp = isApp,
                    Text = text
                });
            }
        }
        catch
        {
        }

        if (frames.Count == 0)
        {
            frames.Add(new CrashFrame
            {
                Index = 0,
                Thread = thread,
                Method = "unavailable",
                IsApp = false,
                Text = "unavailable (the stack trace could not be read)"
            });
        }

        return frames;
    }

    private static int SafeThreadCount()
    {
        try { return Process.GetCurrentProcess().Threads.Count; }
        catch { return 0; }
    }
}
