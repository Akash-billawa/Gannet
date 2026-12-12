using System.Diagnostics;
using System.Globalization;
using System.Reflection;
using System.Runtime.InteropServices;
using System.Text;
using System.Text.RegularExpressions;

namespace Gannet.Core.Diagnostics.CrashReporting;

/// <summary>
/// Stable state dictionary keys emitted by the crash host and read by
/// <see cref="CrashMarkdown"/> and the crash reporter window.
/// </summary>
public static class CrashStateKeys
{
    public const string ExitCode = "exit code";
    public const string LastHeartbeatUtc = "last heartbeat utc";
    public const string StartupPhase = "startup phase";
    public const string ArgumentSummary = "argument summary";
    public const string Environment = "environment";
    public const string ProcessMemoryMb = "process memory mb";
    public const string ProcessThreads = "process threads";
    public const string HandleCount = "handle count";
    public const string GcHeapMb = "gc heap mb";

    public const string PreviousSessionId = "previous session id";
    public const string PreviousProcessId = "previous process id";
    public const string PreviousAppVersion = "previous app version";
    public const string PreviousStartedUtc = "previous started utc";
    public const string PreviousEndedUtc = "previous ended utc";
    public const string PreviousLastHeartbeatUtc = "previous last heartbeat utc";
    public const string PreviousLastBreadcrumbAt = "previous last breadcrumb at";
    public const string PreviousLastBreadcrumbCategory = "previous last breadcrumb category";
    public const string PreviousLastBreadcrumbMessage = "previous last breadcrumb message";
    public const string PreviousStartupPhase = "previous startup phase";
    public const string PreviousArgumentCount = "previous argument count";
    public const string PreviousArgumentSwitches = "previous argument switches";
    public const string PreviousTestMode = "previous test mode";
    public const string PreviousSmokeMode = "previous smoke mode";
    public const string PreviousExitCode = "previous exit code";
    public const string PreviousEnvironment = "previous environment";

    public const string WindowsEvent1 = "windows event 1";
    public const string WindowsEvent2 = "windows event 2";
    public const string WindowsEvent3 = "windows event 3";
}

public readonly record struct CrashProcessSnapshot(
    long WorkingSetBytes,
    long PrivateMemoryBytes,
    int ThreadCount,
    int HandleCount,
    long GcHeapBytes);

/// <summary>
/// Best-effort diagnostic helpers (sanitized arguments, allowlisted environment
/// summary, process counters, and Windows Application Event Log evidence).
/// All operations are guarded and never throw.
/// </summary>
public static partial class CrashDiagnostics
{
    private const int MaxSwitches = 24;
    private const int MaxEventEvidenceCount = 3;
    private const int MaxEventEvidenceLength = 500;
    private const int MaxEventsScanned = 100;

    [GeneratedRegex(@"0x[0-9A-Fa-f]{1,16}", RegexOptions.CultureInvariant, 250)]
    private static partial Regex HexCodeRegex();

    [GeneratedRegex(@"(?:Exception Info|Exception type|Exception)\s*:\s*(?<val>[^\r\n]+)",
        RegexOptions.IgnoreCase | RegexOptions.CultureInvariant, 250)]
    private static partial Regex DotNetExceptionLineRegex();

    [GeneratedRegex(@"Application\s*:\s*(?<val>[^\r\n]+)",
        RegexOptions.IgnoreCase | RegexOptions.CultureInvariant, 250)]
    private static partial Regex DotNetApplicationLineRegex();

    [GeneratedRegex(@"Faulting application name\s*:\s*(?<val>[^,\r\n]+)",
        RegexOptions.IgnoreCase | RegexOptions.CultureInvariant, 250)]
    private static partial Regex AppErrorAppNameRegex();

    [GeneratedRegex(@"Faulting module name\s*:\s*(?<val>[^,\r\n]+)",
        RegexOptions.IgnoreCase | RegexOptions.CultureInvariant, 250)]
    private static partial Regex AppErrorModuleNameRegex();

    [GeneratedRegex(@"Exception code\s*:\s*(?<val>[^\r\n]+)",
        RegexOptions.IgnoreCase | RegexOptions.CultureInvariant, 250)]
    private static partial Regex AppErrorExceptionCodeRegex();

    [GeneratedRegex(@"Fault offset\s*:\s*(?<val>[^\r\n]+)",
        RegexOptions.IgnoreCase | RegexOptions.CultureInvariant, 250)]
    private static partial Regex AppErrorFaultOffsetRegex();

    [GeneratedRegex(@"Faulting process id\s*:\s*(?<val>[^\r\n]+)",
        RegexOptions.IgnoreCase | RegexOptions.CultureInvariant, 250)]
    private static partial Regex AppErrorProcessIdRegex();

    [GeneratedRegex(@"Event Name\s*:\s*(?<val>[^\r\n]+)",
        RegexOptions.IgnoreCase | RegexOptions.CultureInvariant, 250)]
    private static partial Regex WerEventNameRegex();

    [GeneratedRegex(@"Fault bucket\s+(?<val>[^,\r\n]+)",
        RegexOptions.IgnoreCase | RegexOptions.CultureInvariant, 250)]
    private static partial Regex WerFaultBucketRegex();

    [GeneratedRegex(@"^\s*P(?<idx>[1-8])\s*:\s*(?<val>[^\r\n]+)",
        RegexOptions.IgnoreCase | RegexOptions.Multiline | RegexOptions.CultureInvariant, 250)]
    private static partial Regex WerParameterRegex();

    public static (int Count, string Switches, bool HasTestMode, bool HasSmokeMode) SanitizeArguments(
        IReadOnlyList<string>? args)
    {
        if (args is null || args.Count == 0)
            return (0, "", false, false);

        var switches = new List<string>(Math.Min(args.Count, MaxSwitches));
        var hasTestMode = false;
        var hasSmokeMode = false;

        foreach (var raw in args)
        {
            if (string.IsNullOrWhiteSpace(raw)) continue;
            var token = raw.Trim();

            if (string.Equals(token, "--test-mode", StringComparison.Ordinal))
                hasTestMode = true;
            if (token.StartsWith("--smoke", StringComparison.Ordinal))
                hasSmokeMode = true;

            if (!token.StartsWith('-'))
                continue;

            var eq = token.IndexOf('=');
            if (eq > 0)
                token = token[..eq];

            if (token.Length == 0 || switches.Count >= MaxSwitches)
                continue;

            switches.Add(CrashRedactor.Redact(token.ToLowerInvariant()));
        }

        return (args.Count, string.Join(",", switches), hasTestMode, hasSmokeMode);
    }

    public static string FormatArgumentSummary(int count, string? switches, bool hasTestMode, bool hasSmokeMode)
    {
        var switchPart = string.IsNullOrWhiteSpace(switches) ? "none" : switches;
        return string.Create(
            CultureInfo.InvariantCulture,
            $"count={count} switches={switchPart} test={(hasTestMode ? "yes" : "no")} smoke={(hasSmokeMode ? "yes" : "no")}");
    }

    public static string EnvironmentSummary(double? dpi = null)
    {
        var parts = new List<string>(12);

        var processors = SafeGetAllowlistedEnvInt("NUMBER_OF_PROCESSORS")
            ?? SafeGetProcessorCountFallback();
        parts.Add("processors=" + processors);

        var arch = SafeGetAllowlistedEnvToken("PROCESSOR_ARCHITECTURE")
            ?? SafeGetArchitectureFallback();
        parts.Add("arch=" + arch);

        var os = SafeGetAllowlistedEnvToken("OS")
            ?? SafeGetOsFallback();
        parts.Add("os=" + os);

        parts.Add("culture=" + SafeGetCultureName());
        parts.Add("tz=" + SafeGetTimeZoneId());

        parts.Add("dotnet_root=" + HasEnvVar("DOTNET_ROOT"));
        parts.Add("gannet_commit=" + HasEnvVar("GANNET_COMMIT"));
        parts.Add("temp=" + HasEnvVar("TEMP"));
        parts.Add("localappdata=" + HasEnvVar("LOCALAPPDATA"));
        parts.Add("appdata=" + HasEnvVar("APPDATA"));
        parts.Add("userprofile=" + HasEnvVar("USERPROFILE"));

        if (dpi is > 0 && !double.IsNaN(dpi.Value) && !double.IsInfinity(dpi.Value))
        {
            parts.Add(string.Create(CultureInfo.InvariantCulture, $"dpi={dpi.Value:0.##}"));
        }

        return string.Join("; ", parts);
    }

    public static CrashProcessSnapshot ProcessSnapshot()
    {
        long workingSet = 0;
        long privateMemory = 0;
        var threadCount = 0;
        var handleCount = 0;
        long gcHeap = 0;

        try
        {
            using var process = Process.GetCurrentProcess();
            try { workingSet = process.WorkingSet64; } catch { }
            try { privateMemory = process.PrivateMemorySize64; } catch { }
            try { threadCount = process.Threads.Count; } catch { }
            try { handleCount = process.HandleCount; } catch { }
        }
        catch
        {
        }

        try { gcHeap = GC.GetTotalMemory(false); } catch { }

        return new CrashProcessSnapshot(workingSet, privateMemory, threadCount, handleCount, gcHeap);
    }

    public static string BuildEventLogXPathQuery(
        DateTimeOffset previousStartedUtc,
        DateTimeOffset? previousEndedUtcOrReportCreatedUtc,
        DateTimeOffset currentStartedUtc)
    {
        var anchorStart = previousStartedUtc != default
            ? previousStartedUtc
            : currentStartedUtc.AddMinutes(-10);
        var anchorEnd = previousEndedUtcOrReportCreatedUtc is { } ended && ended > currentStartedUtc
            ? ended
            : currentStartedUtc;

        var windowStart = anchorStart.ToUniversalTime().AddMinutes(-5);
        var windowEnd = anchorEnd.ToUniversalTime().AddMinutes(2);

        var startStr = windowStart.ToString("yyyy-MM-ddTHH:mm:ss.fffZ", CultureInfo.InvariantCulture);
        var endStr = windowEnd.ToString("yyyy-MM-ddTHH:mm:ss.fffZ", CultureInfo.InvariantCulture);

        return $"*[System[TimeCreated[@SystemTime>='{startStr}' and @SystemTime<='{endStr}'] and (" +
               "(Provider[@Name='.NET Runtime'] and EventID=1026) or " +
               "(Provider[@Name='Application Error'] and EventID=1000) or " +
               "(Provider[@Name='Windows Error Reporting'] and EventID=1001))]]";
    }

    public static List<string> TryReadWindowsExitEvidence(
        DateTimeOffset previousStartedUtc,
        DateTimeOffset? previousEndedUtcOrReportCreatedUtc,
        DateTimeOffset currentStartedUtc,
        int processId,
        string? appVersion)
    {
        var results = new List<string>();
        if (!OperatingSystem.IsWindows())
            return results;

        try
        {
            var eventLogAsm = Assembly.Load("System.Diagnostics.EventLog");
            var queryType = eventLogAsm.GetType("System.Diagnostics.Eventing.Reader.EventLogQuery", throwOnError: false);
            var readerType = eventLogAsm.GetType("System.Diagnostics.Eventing.Reader.EventLogReader", throwOnError: false);
            var pathTypeEnum = eventLogAsm.GetType("System.Diagnostics.Eventing.Reader.PathType", throwOnError: false);
            if (queryType is null || readerType is null || pathTypeEnum is null)
                return results;

            var logNameValue = Enum.ToObject(pathTypeEnum, 0); // PathType.LogName
            var xpath = BuildEventLogXPathQuery(previousStartedUtc, previousEndedUtcOrReportCreatedUtc, currentStartedUtc);
            var query = Activator.CreateInstance(queryType, "Application", logNameValue, xpath);
            if (query is null)
                return results;

            var reverseProp = queryType.GetProperty("ReverseDirection");
            reverseProp?.SetValue(query, true);

            using var reader = Activator.CreateInstance(readerType, query) as IDisposable;
            if (reader is null)
                return results;

            var readEventMethod = readerType.GetMethod("ReadEvent", Type.EmptyTypes);
            if (readEventMethod is null)
                return results;

            for (var scanned = 0; scanned < MaxEventsScanned && results.Count < MaxEventEvidenceCount; scanned++)
            {
                var recordObj = readEventMethod.Invoke(reader, null);
                if (recordObj is null)
                    break;

                using var recordDisposable = recordObj as IDisposable;
                try
                {
                    var recordType = recordObj.GetType();
                    var providerName = recordType.GetProperty("ProviderName")?.GetValue(recordObj) as string;
                    var eventIdObj = recordType.GetProperty("Id")?.GetValue(recordObj);
                    var eventId = eventIdObj is int id ? id : 0;
                    var timeCreatedObj = recordType.GetProperty("TimeCreated")?.GetValue(recordObj);
                    DateTimeOffset? timeCreatedUtc = timeCreatedObj is DateTime dt
                        ? new DateTimeOffset(DateTime.SpecifyKind(dt, dt.Kind == DateTimeKind.Unspecified ? DateTimeKind.Local : dt.Kind)).ToUniversalTime()
                        : null;

                    string? description = null;
                    try
                    {
                        description = recordType.GetMethod("FormatDescription", Type.EmptyTypes)?.Invoke(recordObj, null) as string;
                    }
                    catch
                    {
                    }

                    var props = ExtractEventRecordProperties(recordObj, recordType);
                    var summary = ParseWindowsEventRecord(
                        providerName,
                        eventId,
                        timeCreatedUtc,
                        description,
                        props,
                        processId,
                        appVersion,
                        requireTargetMatch: true);

                    if (!string.IsNullOrWhiteSpace(summary))
                        results.Add(summary);
                }
                catch
                {
                }
            }
        }
        catch
        {
            return new List<string>();
        }

        return results;
    }

    public static string? ParseWindowsEventRecord(
        string? providerName,
        int eventId,
        DateTimeOffset? timeCreatedUtc,
        string? messageText,
        IReadOnlyList<string>? structuredProperties = null,
        int processId = 0,
        string? appVersion = null,
        bool requireTargetMatch = false)
    {
        if (requireTargetMatch && !MatchesTargetProcessOrApp(messageText, structuredProperties, processId, appVersion))
            return null;

        if (eventId == 1026 || string.Equals(providerName, ".NET Runtime", StringComparison.OrdinalIgnoreCase))
            return ParseDotNetRuntimeEventText(messageText, timeCreatedUtc, structuredProperties);

        if (eventId == 1000 || string.Equals(providerName, "Application Error", StringComparison.OrdinalIgnoreCase))
            return ParseApplicationErrorEventText(messageText, structuredProperties, timeCreatedUtc, processId);

        if (eventId == 1001 || string.Equals(providerName, "Windows Error Reporting", StringComparison.OrdinalIgnoreCase))
            return ParseWerEventText(messageText, structuredProperties, timeCreatedUtc);

        return null;
    }

    public static string? ParseDotNetRuntimeEventText(
        string? messageText,
        DateTimeOffset? timeCreatedUtc = null,
        IReadOnlyList<string>? structuredProperties = null)
    {
        var text = !string.IsNullOrWhiteSpace(messageText)
            ? messageText
            : (structuredProperties is { Count: > 0 } ? string.Join(Environment.NewLine, structuredProperties) : null);

        if (string.IsNullOrWhiteSpace(text))
            return null;

        var fields = new List<string>(4);

        var appMatch = DotNetApplicationLineRegex().Match(text);
        if (appMatch.Success)
            fields.Add("app=" + CleanField(appMatch.Groups["val"].Value));

        var exMatch = DotNetExceptionLineRegex().Match(text);
        if (exMatch.Success)
            fields.Add("exception=" + CleanField(exMatch.Groups["val"].Value));

        var hexMatch = HexCodeRegex().Match(text);
        if (hexMatch.Success && (exMatch.Success == false || !exMatch.Groups["val"].Value.Contains(hexMatch.Value, StringComparison.OrdinalIgnoreCase)))
            fields.Add("code=" + NormalizeHex(hexMatch.Value));

        if (fields.Count == 0)
            return null;

        return FormatEvidenceLine(".NET Runtime 1026", timeCreatedUtc, fields);
    }

    public static string? ParseApplicationErrorEventText(
        string? messageText,
        IReadOnlyList<string>? structuredProperties = null,
        DateTimeOffset? timeCreatedUtc = null,
        int processId = 0)
    {
        string? appName = null;
        string? moduleName = null;
        string? exceptionCode = null;
        string? faultOffset = null;
        string? pidRaw = null;

        if (structuredProperties is { Count: >= 9 })
        {
            appName = CleanField(structuredProperties[0]);
            moduleName = CleanField(structuredProperties[3]);
            exceptionCode = NormalizeHex(CleanField(structuredProperties[6]));
            faultOffset = NormalizeHex(CleanField(structuredProperties[7]));
            pidRaw = CleanField(structuredProperties[8]);
        }

        if (!string.IsNullOrWhiteSpace(messageText))
        {
            if (string.IsNullOrWhiteSpace(appName))
            {
                var m = AppErrorAppNameRegex().Match(messageText);
                if (m.Success) appName = CleanField(m.Groups["val"].Value);
            }
            if (string.IsNullOrWhiteSpace(moduleName))
            {
                var m = AppErrorModuleNameRegex().Match(messageText);
                if (m.Success) moduleName = CleanField(m.Groups["val"].Value);
            }
            if (string.IsNullOrWhiteSpace(exceptionCode))
            {
                var m = AppErrorExceptionCodeRegex().Match(messageText);
                if (m.Success) exceptionCode = NormalizeHex(CleanField(m.Groups["val"].Value));
            }
            if (string.IsNullOrWhiteSpace(faultOffset))
            {
                var m = AppErrorFaultOffsetRegex().Match(messageText);
                if (m.Success) faultOffset = NormalizeHex(CleanField(m.Groups["val"].Value));
            }
            if (string.IsNullOrWhiteSpace(pidRaw))
            {
                var m = AppErrorProcessIdRegex().Match(messageText);
                if (m.Success) pidRaw = CleanField(m.Groups["val"].Value);
            }
        }

        var fields = new List<string>(5);
        if (!string.IsNullOrWhiteSpace(appName)) fields.Add("app=" + appName);
        if (!string.IsNullOrWhiteSpace(moduleName)) fields.Add("module=" + moduleName);
        if (!string.IsNullOrWhiteSpace(exceptionCode)) fields.Add("code=" + exceptionCode);
        if (!string.IsNullOrWhiteSpace(faultOffset)) fields.Add("offset=" + faultOffset);
        if (!string.IsNullOrWhiteSpace(pidRaw))
        {
            var pidLabel = "pid=" + pidRaw;
            if (processId > 0 && TryParseProcessId(pidRaw, out var parsedPid) && parsedPid == processId)
                pidLabel += " (match)";
            fields.Add(pidLabel);
        }

        if (fields.Count == 0)
            return null;

        return FormatEvidenceLine("Application Error 1000", timeCreatedUtc, fields);
    }

    public static string? ParseWerEventText(
        string? messageText,
        IReadOnlyList<string>? structuredProperties = null,
        DateTimeOffset? timeCreatedUtc = null)
    {
        var fields = new List<string>(6);
        string? eventName = null;
        string? bucket = null;
        string? p1 = null;
        string? p4 = null;
        string? p7 = null;
        string? p8 = null;

        if (!string.IsNullOrWhiteSpace(messageText))
        {
            var en = WerEventNameRegex().Match(messageText);
            if (en.Success) eventName = CleanField(en.Groups["val"].Value);

            var fb = WerFaultBucketRegex().Match(messageText);
            if (fb.Success) bucket = CleanField(fb.Groups["val"].Value);

            foreach (Match m in WerParameterRegex().Matches(messageText))
            {
                var idx = m.Groups["idx"].Value;
                var val = CleanField(m.Groups["val"].Value);
                if (string.IsNullOrWhiteSpace(val)) continue;
                switch (idx)
                {
                    case "1": p1 ??= val; break;
                    case "4": p4 ??= val; break;
                    case "7": p7 ??= NormalizeHex(val); break;
                    case "8": p8 ??= NormalizeHex(val); break;
                }
            }
        }

        if (structuredProperties is { Count: > 0 })
        {
            if (string.IsNullOrWhiteSpace(bucket) && structuredProperties.Count > 0)
                bucket = CleanField(structuredProperties[0]);
            if (string.IsNullOrWhiteSpace(eventName) && structuredProperties.Count > 2)
                eventName = CleanField(structuredProperties[2]);
            if (string.IsNullOrWhiteSpace(p1) && structuredProperties.Count > 4)
                p1 = CleanField(structuredProperties[4]);
            if (string.IsNullOrWhiteSpace(p4) && structuredProperties.Count > 7)
                p4 = CleanField(structuredProperties[7]);
            if (string.IsNullOrWhiteSpace(p7) && structuredProperties.Count > 10)
                p7 = NormalizeHex(CleanField(structuredProperties[10]));
            if (string.IsNullOrWhiteSpace(p8) && structuredProperties.Count > 11)
                p8 = NormalizeHex(CleanField(structuredProperties[11]));
        }

        if (!string.IsNullOrWhiteSpace(eventName)) fields.Add("event=" + eventName);
        if (!string.IsNullOrWhiteSpace(bucket)) fields.Add("bucket=" + bucket);
        if (!string.IsNullOrWhiteSpace(p1)) fields.Add("app=" + p1);
        if (!string.IsNullOrWhiteSpace(p4)) fields.Add("module=" + p4);
        if (!string.IsNullOrWhiteSpace(p7)) fields.Add("code=" + p7);
        if (!string.IsNullOrWhiteSpace(p8)) fields.Add("offset=" + p8);

        if (fields.Count == 0)
            return null;

        return FormatEvidenceLine("WER 1001", timeCreatedUtc, fields);
    }

    private static bool MatchesTargetProcessOrApp(
        string? messageText,
        IReadOnlyList<string>? properties,
        int processId,
        string? appVersion)
    {
        if (ContainsTargetAppName(messageText))
            return true;

        if (properties is not null)
        {
            foreach (var p in properties)
            {
                if (ContainsTargetAppName(p))
                    return true;
            }
        }

        if (processId > 0)
        {
            var dec = processId.ToString(CultureInfo.InvariantCulture);
            var hex = "0x" + processId.ToString("x", CultureInfo.InvariantCulture);
            if (!string.IsNullOrWhiteSpace(messageText) &&
                (messageText.Contains(hex, StringComparison.OrdinalIgnoreCase) ||
                 Regex.IsMatch(messageText, $@"\b{Regex.Escape(dec)}\b", RegexOptions.CultureInvariant)))
            {
                return true;
            }

            if (properties is not null)
            {
                foreach (var p in properties)
                {
                    if (TryParseProcessId(p, out var parsed) && parsed == processId)
                        return true;
                }
            }
        }

        _ = appVersion;
        return false;
    }

    private static bool ContainsTargetAppName(string? text) =>
        !string.IsNullOrWhiteSpace(text) &&
        text.Contains("Gannet", StringComparison.OrdinalIgnoreCase);

    private static bool TryParseProcessId(string? raw, out int pid)
    {
        pid = 0;
        if (string.IsNullOrWhiteSpace(raw)) return false;
        var s = raw.Trim();
        if (s.StartsWith("0x", StringComparison.OrdinalIgnoreCase))
            return int.TryParse(s[2..], NumberStyles.HexNumber, CultureInfo.InvariantCulture, out pid) && pid > 0;
        return int.TryParse(s, NumberStyles.Integer, CultureInfo.InvariantCulture, out pid) && pid > 0;
    }

    private static IReadOnlyList<string>? ExtractEventRecordProperties(object recordObj, Type recordType)
    {
        try
        {
            if (recordType.GetProperty("Properties")?.GetValue(recordObj) is not System.Collections.IEnumerable enumerable)
                return null;

            var list = new List<string>();
            foreach (var prop in enumerable)
            {
                if (prop is null)
                {
                    list.Add("");
                    continue;
                }

                var val = prop.GetType().GetProperty("Value")?.GetValue(prop);
                list.Add(val?.ToString() ?? "");
            }
            return list;
        }
        catch
        {
            return null;
        }
    }

    private static string FormatEvidenceLine(string sourceLabel, DateTimeOffset? timeCreatedUtc, List<string> fields)
    {
        var header = timeCreatedUtc is { } utc
            ? $"{sourceLabel} ({utc.ToUniversalTime():O}): "
            : $"{sourceLabel}: ";
        var raw = header + string.Join("; ", fields);
        var redacted = CrashRedactor.Redact(raw);
        if (redacted.Length <= MaxEventEvidenceLength)
            return redacted;
        return redacted[..(MaxEventEvidenceLength - 3)].TrimEnd() + "...";
    }

    private static string CleanField(string? value)
    {
        if (string.IsNullOrWhiteSpace(value)) return "";
        var sb = new StringBuilder(value.Length);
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
        }
        return sb.ToString().Trim();
    }

    private static string NormalizeHex(string? value)
    {
        if (string.IsNullOrWhiteSpace(value)) return "";
        var s = value.Trim();
        if (s.StartsWith("0x", StringComparison.OrdinalIgnoreCase))
            return "0x" + s[2..].ToUpperInvariant();
        var isHex = s.Length is >= 4 and <= 16 && s.All(Uri.IsHexDigit);
        return isHex ? "0x" + s.ToUpperInvariant() : s;
    }

    private static string? SafeGetAllowlistedEnvInt(string name)
    {
        try
        {
            var value = Environment.GetEnvironmentVariable(name);
            if (!string.IsNullOrWhiteSpace(value) &&
                int.TryParse(value.Trim(), NumberStyles.Integer, CultureInfo.InvariantCulture, out var parsed) &&
                parsed > 0)
            {
                return parsed.ToString(CultureInfo.InvariantCulture);
            }
        }
        catch { }
        return null;
    }

    private static string? SafeGetAllowlistedEnvToken(string name)
    {
        try
        {
            var value = Environment.GetEnvironmentVariable(name);
            if (!string.IsNullOrWhiteSpace(value))
            {
                var cleaned = CleanField(CrashRedactor.Redact(value));
                if (!string.IsNullOrWhiteSpace(cleaned))
                    return cleaned.Length > 64 ? cleaned[..64] : cleaned;
            }
        }
        catch { }
        return null;
    }

    private static string SafeGetProcessorCountFallback()
    {
        try { return Environment.ProcessorCount.ToString(CultureInfo.InvariantCulture); }
        catch { return "unavailable"; }
    }

    private static string SafeGetArchitectureFallback()
    {
        try { return RuntimeInformation.ProcessArchitecture.ToString(); }
        catch { return "unavailable"; }
    }

    private static string SafeGetOsFallback()
    {
        try { return CleanField(RuntimeInformation.OSDescription); }
        catch { return "unavailable"; }
    }

    private static string SafeGetCultureName()
    {
        try
        {
            var name = CultureInfo.CurrentCulture.Name;
            return string.IsNullOrWhiteSpace(name) ? "invariant" : name;
        }
        catch
        {
            return "unavailable";
        }
    }

    private static string SafeGetTimeZoneId()
    {
        try
        {
            var id = TimeZoneInfo.Local.Id;
            return string.IsNullOrWhiteSpace(id) ? "unavailable" : CleanField(id);
        }
        catch
        {
            return "unavailable";
        }
    }

    private static string HasEnvVar(string name)
    {
        try { return string.IsNullOrWhiteSpace(Environment.GetEnvironmentVariable(name)) ? "no" : "yes"; }
        catch { return "unavailable"; }
    }
}
