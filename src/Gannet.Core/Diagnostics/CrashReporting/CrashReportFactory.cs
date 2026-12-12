using System.ComponentModel;
using System.Diagnostics;
using System.Globalization;
using System.Reflection;
using System.Runtime.InteropServices;
using System.Text;
using System.Text.RegularExpressions;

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
    public List<string>? SampledUiStack { get; set; }
}

/// <summary>
/// Collects metadata and turns an exception into the ordered report model.
/// Nothing here depends on the UI thread, window objects or live engine state.
/// </summary>
public static class CrashReportFactory
{
    private const int MaxSummaryLength = 320;
    private const int MaxErrorTextLength = 1000;
    private const int MaxSampledFrames = 40;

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

        var threadName = kind == CrashKinds.Freeze ? "UI" : "Crash";

        if (exception is not null)
        {
            report.Error = BuildError(exception);
            report.StackTrace = BuildFrames(exception, threadName);
        }
        else
        {
            if (!string.IsNullOrWhiteSpace(context.SyntheticErrorType))
            {
                report.Error = BuildSyntheticError(kind, context.SyntheticErrorType, context.SyntheticErrorMessage);
            }

            report.StackTrace = BuildSampledFrames(context.SampledUiStack, threadName, context.StackUnavailableNote);
        }

        if (report.Error is not null)
        {
            report.Error.Message = NormalizeSingleLine(CrashRedactor.Redact(report.Error.Message), MaxErrorTextLength);
            var cause = NormalizeSingleLine(CrashRedactor.Redact(report.Error.CauseChain), MaxErrorTextLength);
            report.Error.CauseChain = string.IsNullOrEmpty(cause) ? "unavailable" : cause;
            report.Error.Code = NormalizeOptionalErrorField(report.Error.Code);
            report.Error.Source = NormalizeOptionalErrorField(report.Error.Source);
        }

        report.Summary = BuildSummary(kind, exception, context, report.StackTrace);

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

    private static string BuildSummary(
        string kind,
        Exception? exception,
        CrashCaptureContext context,
        List<CrashFrame> frames)
    {
        string raw;
        if (exception is not null)
        {
            if (!string.IsNullOrWhiteSpace(context.Summary))
            {
                raw = CrashRedactor.Redact(context.Summary);
            }
            else
            {
                var type = exception.GetType().FullName ?? exception.GetType().Name;
                var message = NormalizeSingleLine(CrashRedactor.Redact(exception.Message), MaxErrorTextLength);
                var head = string.IsNullOrEmpty(message) ? type : $"{type}: {message}";
                var firstApp = frames.FirstOrDefault(f => f.IsApp);
                raw = firstApp is not null
                    ? $"{head} ({FormatFrameLocation(firstApp)})"
                    : head;
            }
        }
        else if (kind == CrashKinds.Freeze)
        {
            if (!string.IsNullOrWhiteSpace(context.Summary))
            {
                raw = CrashRedactor.Redact(context.Summary);
            }
            else if (frames.FirstOrDefault(f => f.IsApp) is { } topApp)
            {
                raw = $"Gannet stopped responding (last UI frame: {topApp.Method})";
            }
            else
            {
                raw = DefaultSummary(kind);
            }
        }
        else
        {
            if (!string.IsNullOrWhiteSpace(context.Summary))
            {
                raw = CrashRedactor.Redact(context.Summary);
            }
            else if (!string.IsNullOrWhiteSpace(context.SyntheticErrorType))
            {
                var type = NormalizeSingleLine(CrashRedactor.Redact(context.SyntheticErrorType), MaxErrorTextLength);
                var message = NormalizeSingleLine(
                    CrashRedactor.Redact(context.SyntheticErrorMessage ?? "unavailable"),
                    MaxErrorTextLength);
                if (string.IsNullOrEmpty(message)) message = "unavailable";
                var head = $"{type}: {message}";
                var firstApp = frames.FirstOrDefault(f => f.IsApp);
                raw = firstApp is not null
                    ? $"{head} ({FormatFrameLocation(firstApp)})"
                    : head;
            }
            else
            {
                raw = DefaultSummary(kind);
            }
        }

        var normalized = NormalizeSingleLine(raw, MaxSummaryLength);
        return string.IsNullOrEmpty(normalized) ? DefaultSummary(kind) : normalized;
    }

    private static string FormatFrameLocation(CrashFrame frame)
    {
        var location = $"at {frame.Method}";
        if (!string.IsNullOrWhiteSpace(frame.File))
        {
            var fileName = Path.GetFileName(frame.File);
            if (string.IsNullOrWhiteSpace(fileName)) fileName = frame.File;
            location += $" in {fileName}";
            if (frame.Line is > 0) location += $":{frame.Line}";
        }
        return location;
    }

    private static List<CrashFrame> BuildSampledFrames(
        List<string>? sampledUiStack,
        string thread,
        string? unavailableNote)
    {
        var frames = new List<CrashFrame>();
        if (sampledUiStack is not null)
        {
            foreach (var rawLine in sampledUiStack)
            {
                if (frames.Count >= MaxSampledFrames) break;
                if (string.IsNullOrWhiteSpace(rawLine)) continue;

                var line = NormalizeSingleLine(CrashRedactor.Redact(rawLine), MaxErrorTextLength);
                if (string.IsNullOrEmpty(line)) continue;

                var (method, file, lineNum) = ParseSampledFrame(line);
                var isApp = line.Contains("Gannet", StringComparison.OrdinalIgnoreCase) ||
                            method.Contains("Gannet", StringComparison.OrdinalIgnoreCase);
                var text = isApp && !line.StartsWith("[APP]", StringComparison.OrdinalIgnoreCase)
                    ? "[APP] " + line
                    : line;

                frames.Add(new CrashFrame
                {
                    Index = frames.Count,
                    Thread = thread,
                    Method = method,
                    File = file,
                    Line = lineNum,
                    IsApp = isApp,
                    Text = text
                });
            }
        }

        if (frames.Count == 0)
        {
            frames.Add(new CrashFrame
            {
                Index = 0,
                Thread = thread,
                Method = "unavailable",
                IsApp = false,
                Text = CrashRedactor.Redact(unavailableNote ??
                    "unavailable (no managed stack was available for this failure)")
            });
        }

        return frames;
    }

    private static (string Method, string? File, int? Line) ParseSampledFrame(string line)
    {
        var work = line.Trim();
        if (work.StartsWith("[APP]", StringComparison.OrdinalIgnoreCase))
            work = work[5..].TrimStart();
        if (work.StartsWith("at ", StringComparison.OrdinalIgnoreCase))
            work = work[3..].TrimStart();

        string method;
        string? file = null;
        int? lineNum = null;

        var inIndex = work.IndexOf(" in ", StringComparison.OrdinalIgnoreCase);
        if (inIndex >= 0)
        {
            method = work[..inIndex].Trim();
            var location = work[(inIndex + 4)..].Trim();
            ParseLocation(location, out file, out lineNum);
        }
        else
        {
            method = work.Trim();
        }

        if (string.IsNullOrWhiteSpace(method)) method = "unavailable";
        return (method, file, lineNum);
    }

    private static void ParseLocation(string location, out string? file, out int? lineNum)
    {
        file = null;
        lineNum = null;
        if (string.IsNullOrWhiteSpace(location)) return;

        string? filePart = null;
        var lineMarkerIdx = location.LastIndexOf(":line ", StringComparison.OrdinalIgnoreCase);
        if (lineMarkerIdx >= 0)
        {
            filePart = location[..lineMarkerIdx].Trim();
            var lineText = location[(lineMarkerIdx + 6)..].Trim();
            if (int.TryParse(lineText, NumberStyles.Integer, CultureInfo.InvariantCulture, out var parsed) && parsed > 0)
                lineNum = parsed;
        }
        else
        {
            var lastColon = location.LastIndexOf(':');
            var isDriveColon = lastColon == 1 && location.Length > 2 && (location[2] == '\\' || location[2] == '/');
            if (lastColon > 0 && !isDriveColon)
            {
                var lineText = location[(lastColon + 1)..].Trim();
                if (int.TryParse(lineText, NumberStyles.Integer, CultureInfo.InvariantCulture, out var parsed) && parsed > 0)
                {
                    filePart = location[..lastColon].Trim();
                    lineNum = parsed;
                }
                else
                {
                    filePart = location;
                }
            }
            else
            {
                filePart = location;
            }
        }

        file = string.IsNullOrWhiteSpace(filePart) ? null : CrashRedactor.RedactPath(filePart);
    }

    private static string NormalizeSingleLine(string? value, int maxLength)
    {
        if (string.IsNullOrWhiteSpace(value)) return "";
        var sb = new StringBuilder(Math.Min(value.Length, maxLength + 16));
        var prevSpace = true;
        foreach (var ch in value)
        {
            if (char.IsWhiteSpace(ch))
            {
                if (!prevSpace)
                {
                    sb.Append(' ');
                    prevSpace = true;
                }
            }
            else
            {
                sb.Append(ch);
                prevSpace = false;
            }

            if (sb.Length > maxLength + 16) break;
        }

        var result = sb.ToString().TrimEnd();
        if (result.Length <= maxLength) return result;
        return maxLength <= 3 ? result[..maxLength] : result[..(maxLength - 3)].TrimEnd() + "...";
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

        string? code = null;
        string? source = null;

        if (exception is Win32Exception win32)
        {
            code = string.Format(CultureInfo.InvariantCulture, "0x{0:X8}", win32.NativeErrorCode);
            source = !string.IsNullOrWhiteSpace(win32.Message)
                ? win32.Message
                : win32.GetType().Name;
        }
        else if (exception is ExternalException external && external.ErrorCode != 0)
        {
            code = string.Format(CultureInfo.InvariantCulture, "0x{0:X8}", external.ErrorCode);
            source = exception.GetType().Name;
        }
        else
        {
            if (exception.HResult != 0)
                code = string.Format(CultureInfo.InvariantCulture, "0x{0:X8}", exception.HResult);
            source = exception.GetType().Name;
        }

        return new CrashError
        {
            Type = exception.GetType().FullName ?? exception.GetType().Name,
            Message = CrashRedactor.Redact(exception.Message),
            CauseChain = string.Join(" -> caused by: ", chain.Skip(1)) is { Length: > 0 } cause
                ? cause
                : "unavailable",
            Code = code,
            Source = source
        };
    }

    private static CrashError BuildSyntheticError(string kind, string errorType, string? errorMessage)
    {
        string? code = null;
        string? source = null;

        if (string.Equals(kind, CrashKinds.NativeCrash, StringComparison.Ordinal))
        {
            code = TryExtractHexCode(errorType);
            source = "Native exception";
        }
        else if (!string.Equals(kind, CrashKinds.Freeze, StringComparison.Ordinal))
        {
            code = null;
            source = !string.IsNullOrWhiteSpace(errorType) &&
                     !string.Equals(errorType, "NonExceptionObject", StringComparison.Ordinal)
                ? errorType
                : null;
        }

        return new CrashError
        {
            Type = CrashRedactor.Redact(errorType),
            Message = CrashRedactor.Redact(errorMessage ?? "unavailable"),
            CauseChain = "unavailable",
            Code = code,
            Source = source
        };
    }

    private static string? TryExtractHexCode(string? text)
    {
        if (string.IsNullOrWhiteSpace(text)) return null;
        var match = Regex.Match(text, @"0x([0-9A-Fa-f]{1,8})\b", RegexOptions.CultureInvariant);
        if (!match.Success) return null;
        return "0x" + match.Groups[1].Value.ToUpperInvariant();
    }

    private static string? NormalizeOptionalErrorField(string? value)
    {
        if (string.IsNullOrWhiteSpace(value)) return null;
        var normalized = NormalizeSingleLine(CrashRedactor.Redact(value), MaxErrorTextLength);
        return string.IsNullOrEmpty(normalized) ? null : normalized;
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
