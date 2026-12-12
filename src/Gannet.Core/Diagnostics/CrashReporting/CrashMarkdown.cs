using System.Globalization;
using System.Text;

namespace Gannet.Core.Diagnostics.CrashReporting;

/// <summary>
/// Renders the report for people and AI. The order is intentional: summary,
/// metadata, error, stack, actions, state, logs, user text, other threads,
/// modules. Missing data is written as "unavailable"; no cause is invented.
/// </summary>
public static class CrashMarkdown
{
    public static string Render(CrashReport report)
    {
        var sb = new StringBuilder();
        sb.AppendLine(CrashReport.AiNote);
        sb.AppendLine();
        sb.AppendLine("# Gannet crash report");
        sb.AppendLine();

        sb.AppendLine("## Summary");
        sb.AppendLine();
        sb.AppendLine(Value(report.Summary));
        sb.AppendLine();

        sb.AppendLine("## Error detail");
        sb.AppendLine();
        AppendErrorDetail(sb, report);
        sb.AppendLine();

        sb.AppendLine("## Diagnosis");
        sb.AppendLine();
        var diagnosisFacts = CollectDiagnosisFacts(report);
        if (diagnosisFacts.Count == 0)
        {
            sb.AppendLine("unavailable");
        }
        else
        {
            foreach (var (label, value) in diagnosisFacts)
                sb.AppendLine($"- {label}: {value}");
        }
        sb.AppendLine();

        sb.AppendLine("## Metadata");
        sb.AppendLine();
        sb.AppendLine($"- Report ID: {Value(report.ReportId)}");
        sb.AppendLine($"- Schema version: {report.SchemaVersion.ToString(CultureInfo.InvariantCulture)}");
        sb.AppendLine($"- Crash type: {Value(report.Kind)}");
        sb.AppendLine($"- Fingerprint: {Value(report.Fingerprint)}");
        sb.AppendLine($"- UTC time: {report.CreatedUtc:O}");
        sb.AppendLine($"- App version: {Value(report.Metadata.AppVersion)}");
        sb.AppendLine($"- Build: {Value(report.Metadata.Build)}");
        sb.AppendLine($"- Commit: {Value(report.Metadata.Commit)}");
        sb.AppendLine($"- OS: {Value(report.Metadata.OperatingSystem)}");
        sb.AppendLine($"- Architecture: {Value(report.Metadata.Architecture)}");
        sb.AppendLine($"- Uptime: {FormatUptime(report.Metadata.UptimeSeconds)}");
        sb.AppendLine($"- Memory working set: {FormatBytes(report.Metadata.WorkingSetBytes)}");
        sb.AppendLine($"- Process ID: {(report.Metadata.ProcessId > 0 ? report.Metadata.ProcessId.ToString(CultureInfo.InvariantCulture) : "unavailable")}");
        sb.AppendLine($"- UI thread ID: {(report.Metadata.UiThreadId > 0 ? report.Metadata.UiThreadId.ToString(CultureInfo.InvariantCulture) : "unavailable")}");
        sb.AppendLine($"- Process start UTC: {(report.Metadata.ProcessStartedUtc is { } started ? started.ToString("O", CultureInfo.InvariantCulture) : "unavailable")}");
        sb.AppendLine($"- Crash dump: {Value(report.DumpPath ?? "unavailable")}");
        sb.AppendLine();

        // No exception object means no error block: do not print a placeholder
        // "Abnormal exit" type that reads like a template.
        if (report.Error is not null)
        {
            sb.AppendLine("## Error");
            sb.AppendLine();
            sb.AppendLine($"- Exception type: {Value(report.Error.Type)}");
            sb.AppendLine($"- Message: {Value(report.Error.Message)}");
            sb.AppendLine($"- Causes: {Value(report.Error.CauseChain)}");
            sb.AppendLine();
        }

        sb.AppendLine("## Stack trace");
        sb.AppendLine();
        sb.AppendLine("Crashing or frozen thread first. `[APP]` marks Gannet's own frames.");
        sb.AppendLine();
        if (report.StackTrace.Count == 0)
        {
            sb.AppendLine("unavailable");
        }
        else
        {
            AppendFence(sb, string.Join(Environment.NewLine,
                report.StackTrace.OrderBy(f => f.Index).Select(f => f.Text)));
        }
        sb.AppendLine();

        sb.AppendLine("## Last actions");
        sb.AppendLine();
        if (report.Breadcrumbs.Count == 0)
        {
            sb.AppendLine("unavailable");
        }
        else
        {
            foreach (var breadcrumb in report.Breadcrumbs.TakeLast(50))
            {
                sb.AppendLine($"- {breadcrumb.At:O} [{Value(breadcrumb.Category)}] {Value(breadcrumb.Message)}");
            }
        }
        sb.AppendLine();

        sb.AppendLine("## State");
        sb.AppendLine();
        if (report.State.Values.Count == 0)
        {
            sb.AppendLine("unavailable");
        }
        else
        {
            foreach (var pair in report.State.Values.OrderBy(p => p.Key, StringComparer.OrdinalIgnoreCase))
                sb.AppendLine($"- {Value(pair.Key)}: {Value(pair.Value)}");
        }
        sb.AppendLine();

        sb.AppendLine("## Recent logs");
        sb.AppendLine();
        if (report.RecentLogs.Count == 0)
        {
            sb.AppendLine("unavailable");
        }
        else
        {
            AppendFence(sb, string.Join(Environment.NewLine, report.RecentLogs.TakeLast(100)));
        }
        sb.AppendLine();

        sb.AppendLine("## User description");
        sb.AppendLine();
        if (string.IsNullOrWhiteSpace(report.UserDescription))
        {
            sb.AppendLine("unavailable");
        }
        else
        {
            AppendFence(sb, report.UserDescription.Trim());
        }
        sb.AppendLine();

        sb.AppendLine("## Other threads");
        sb.AppendLine();
        if (report.OtherThreads.Count == 0)
        {
            sb.AppendLine("unavailable");
        }
        else
        {
            foreach (var thread in report.OtherThreads.OrderByDescending(t => t.IsUi).Take(64))
            {
                sb.AppendLine($"### Thread {thread.Id}: {Value(thread.Name)} ({(thread.IsUi ? "UI" : "background")})");
                sb.AppendLine();
                sb.AppendLine($"State: {Value(thread.State)}");
                sb.AppendLine();
                if (thread.Stack.Count == 0) sb.AppendLine("unavailable");
                else AppendFence(sb, string.Join(Environment.NewLine, thread.Stack));
                sb.AppendLine();
            }
        }
        sb.AppendLine();

        sb.AppendLine("## Loaded modules");
        sb.AppendLine();
        if (report.Modules.Count == 0)
        {
            sb.AppendLine("unavailable");
        }
        else
        {
            AppendFence(sb, string.Join(Environment.NewLine,
                report.Modules.OrderBy(m => m.Name, StringComparer.OrdinalIgnoreCase)
                    .Select(m => $"{m.Name} {m.Version} | {m.Path}")));
        }

        return sb.ToString();
    }

    private static void AppendErrorDetail(StringBuilder sb, CrashReport report)
    {
        if (report.Error is null)
        {
            sb.AppendLine("No error was captured for this report.");
            return;
        }

        sb.AppendLine($"{Value(report.Error.Type)}: {Value(report.Error.Message)}");

        var frame = PickErrorDetailFrame(report.StackTrace);
        if (frame is not null)
        {
            var hasFile = IsUsable(frame.File);
            var hasLine = frame.Line is > 0;
            if (hasFile || hasLine)
            {
                var lineBuilder = new StringBuilder("  ");
                if (hasFile)
                {
                    lineBuilder.Append($"File \"{frame.File!.Trim()}\"");
                    if (hasLine)
                        lineBuilder.Append($", line {frame.Line!.Value.ToString(CultureInfo.InvariantCulture)}");
                }
                else
                {
                    lineBuilder.Append($"line {frame.Line!.Value.ToString(CultureInfo.InvariantCulture)}");
                }

                if (IsUsable(frame.Method))
                    lineBuilder.Append($", in {frame.Method.Trim()}");

                sb.AppendLine(lineBuilder.ToString());
            }
        }

        if (IsUsable(report.Error.CauseChain))
        {
            sb.AppendLine($"Caused by: {report.Error.CauseChain.Trim()}");
        }
    }

    private static CrashFrame? PickErrorDetailFrame(List<CrashFrame> stackTrace)
    {
        if (stackTrace.Count == 0) return null;
        var ordered = stackTrace.OrderBy(f => f.Index).ToList();
        return ordered.FirstOrDefault(f => f.IsApp)
               ?? ordered.FirstOrDefault(f => IsUsable(f.File) || f.Line is > 0);
    }

    public static IReadOnlyList<(string Label, string Value)> CollectDiagnosisFacts(CrashReport report)
    {
        var facts = new List<(string Label, string Value)>();

        if (IsUsable(report.Error?.Code))
            facts.Add(("Code", report.Error!.Code!.Trim()));

        if (IsUsable(report.Error?.Source))
            facts.Add(("Source", report.Error!.Source!.Trim()));

        var exitCode = TryGetUsableState(report.State, CrashStateKeys.ExitCode, CrashStateKeys.PreviousExitCode);
        if (exitCode is not null)
            facts.Add(("Exit code", exitCode));

        var lastHeartbeat = TryGetUsableState(report.State, CrashStateKeys.LastHeartbeatUtc, CrashStateKeys.PreviousLastHeartbeatUtc);
        if (lastHeartbeat is not null)
            facts.Add(("Last heartbeat", lastHeartbeat));

        if (report.Breadcrumbs.Count > 0)
        {
            var last = report.Breadcrumbs[^1];
            if (IsUsable(last.Message))
            {
                facts.Add(("Last action", $"{last.At:O} [{Value(last.Category)}] {last.Message.Trim()}"));
            }
        }

        var phase = TryGetUsableState(report.State, CrashStateKeys.StartupPhase, CrashStateKeys.PreviousStartupPhase);
        if (phase is not null)
            facts.Add(("Phase", phase));

        var arguments = TryGetUsableState(report.State, CrashStateKeys.ArgumentSummary)
            ?? BuildPreviousArgumentSummary(report.State);
        if (arguments is not null)
            facts.Add(("Arguments", arguments));

        var environment = TryGetUsableState(report.State, CrashStateKeys.Environment, CrashStateKeys.PreviousEnvironment);
        if (environment is not null)
            facts.Add(("Environment", environment));

        var memoryThreads = BuildMemoryThreadsSummary(report);
        if (memoryThreads is not null)
            facts.Add(("Memory/threads", memoryThreads));

        foreach (var eventKey in new[] { CrashStateKeys.WindowsEvent1, CrashStateKeys.WindowsEvent2, CrashStateKeys.WindowsEvent3 })
        {
            var winEvent = TryGetUsableState(report.State, eventKey);
            if (winEvent is not null)
                facts.Add(("Windows event", winEvent));
        }

        return facts;
    }

    private static string? TryGetUsableState(CrashState? state, params string[] keys)
    {
        if (state?.Values is null || state.Values.Count == 0) return null;
        foreach (var key in keys)
        {
            if (state.Values.TryGetValue(key, out var raw) && IsUsable(raw))
                return raw.Trim();
        }
        return null;
    }

    private static string? BuildPreviousArgumentSummary(CrashState? state)
    {
        var count = TryGetUsableState(state, CrashStateKeys.PreviousArgumentCount);
        var switches = TryGetUsableState(state, CrashStateKeys.PreviousArgumentSwitches);
        var testMode = TryGetUsableState(state, CrashStateKeys.PreviousTestMode);
        var smokeMode = TryGetUsableState(state, CrashStateKeys.PreviousSmokeMode);

        var parts = new List<string>(4);
        if (count is not null) parts.Add("count=" + count);
        if (switches is not null) parts.Add("switches=" + switches);
        if (testMode is not null) parts.Add("test=" + testMode);
        if (smokeMode is not null) parts.Add("smoke=" + smokeMode);

        return parts.Count > 0 ? string.Join(" ", parts) : null;
    }

    private static string? BuildMemoryThreadsSummary(CrashReport report)
    {
        var parts = new List<string>(4);

        if (report.Metadata.WorkingSetBytes > 0)
            parts.Add("working set " + FormatBytes(report.Metadata.WorkingSetBytes));
        else if (TryGetUsableState(report.State, CrashStateKeys.ProcessMemoryMb) is { } memMb)
            parts.Add("working set " + memMb + " MiB");

        if (TryGetUsableState(report.State, CrashStateKeys.GcHeapMb) is { } gcMb)
            parts.Add("GC heap " + gcMb + " MiB");

        if (TryGetUsableState(report.State, CrashStateKeys.ProcessThreads) is { } threads)
            parts.Add(threads + " threads");

        if (TryGetUsableState(report.State, CrashStateKeys.HandleCount) is { } handles)
            parts.Add(handles + " handles");

        return parts.Count > 0 ? string.Join("; ", parts) : null;
    }

    private static bool IsUsable(string? value) =>
        !string.IsNullOrWhiteSpace(value) &&
        !string.Equals(value.Trim(), "unavailable", StringComparison.OrdinalIgnoreCase);

    private static string Value(string? value) =>
        string.IsNullOrWhiteSpace(value) ? "unavailable" : value;

    private static void AppendFence(StringBuilder sb, string content)
    {
        var ticks = "```";
        while (content.Contains(ticks, StringComparison.Ordinal)) ticks += "`";
        sb.AppendLine(ticks);
        sb.AppendLine(content);
        sb.AppendLine(ticks);
    }

    private static string FormatUptime(double seconds)
    {
        if (seconds <= 0) return "unavailable";
        var span = TimeSpan.FromSeconds(seconds);
        return $"{(int)span.TotalHours:00}:{span.Minutes:00}:{span.Seconds:00}";
    }

    private static string FormatBytes(long bytes)
    {
        if (bytes <= 0) return "unavailable";
        return $"{bytes / (1024d * 1024d):0.0} MiB ({bytes.ToString(CultureInfo.InvariantCulture)} bytes)";
    }
}
