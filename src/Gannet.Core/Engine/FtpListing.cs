using System.Globalization;
using System.Net.Sockets;
using System.Text;
using System.Text.RegularExpressions;
using Gannet.Core.Networking;

namespace Gannet.Core.Engine;

/// <summary>Which listing command produced an FTP directory listing.</summary>
public enum FtpListingMode
{
    Mlsd,
    List
}

/// <summary>One direct child of a listed FTP directory.</summary>
public sealed record FtpListingEntry(
    string Name,
    string Path,
    bool IsDirectory,
    bool IsSymbolicLink,
    long? Size,
    DateTimeOffset? Modified)
{
    /// <summary>RFC 1123 timestamp used by GrabberFile.LastModified, or empty.</summary>
    public string LastModifiedText =>
        Modified?.ToUniversalTime().ToString("R", CultureInfo.InvariantCulture) ?? "";
}

/// <summary>Parser output. Issues are non-fatal lines the caller should surface.</summary>
public sealed record FtpListingParseResult(
    IReadOnlyList<FtpListingEntry> Entries,
    IReadOnlyList<string> Issues,
    bool Truncated);

/// <summary>Client output including the command that actually succeeded.</summary>
public sealed record FtpListingResult(
    FtpListingMode Mode,
    IReadOnlyList<FtpListingEntry> Entries,
    IReadOnlyList<string> Issues,
    bool Truncated);

/// <summary>
/// Parses MLSD (RFC 3659) and common LIST outputs. It never recurses and never
/// turns a malformed line into a fabricated entry: malformed lines become
/// issues so an unreadable directory cannot masquerade as an empty one.
/// </summary>
public static class FtpListingParser
{
    public const int MaxEntries = 5000;
    private const int MaxNameLength = 1024;
    private const int MaxIssueLineLength = 160;

    // Unix: -rw-r--r-- 1 owner group 1234 Oct 28 12:00 name with spaces
    // The size is anchored directly before the month so missing owner/group
    // fields still parse. Standard listings always match this shape.
    private static readonly Regex UnixList = new(
        @"^(?<kind>[bcdlps-])[rwxStTs-]{9}[.@+]?\s+.*?\s(?<size>\d+)\s+" +
        @"(?<month>[A-Za-z]{3})\s+(?<day>\d{1,2})\s+" +
        @"(?<when>\d{1,2}:\d{2}(?::\d{2})?|\d{4})\s+(?<name>.+)$",
        RegexOptions.Compiled | RegexOptions.CultureInvariant);

    // Windows/IIS: 10-28-26  12:00PM       <DIR>          name
    private static readonly Regex WindowsList = new(
        @"^(?<date>\d{1,2}[-/]\d{1,2}[-/]\d{2,4})\s+" +
        @"(?<time>\d{1,2}:\d{2}(?::\d{2})?\s*[APap][Mm]?)\s+" +
        @"(?<size><DIR>|\d+)\s+(?<name>.+)$",
        RegexOptions.Compiled | RegexOptions.CultureInvariant);

    private static readonly string[] ListDateFormats =
    [
        "M-d-yy", "M-d-yyyy", "MM-dd-yy", "MM-dd-yyyy",
        "M/d/yy", "M/d/yyyy", "MM/dd/yy", "MM/dd/yyyy"
    ];

    private static readonly string[] ListTimeFormats =
    [
        "h:mm tt", "hh:mm tt", "h:mm:ss tt", "hh:mm:ss tt",
        "h:mmtt", "hh:mmtt", "h:mm:sstt", "hh:mm:sstt",
        "H:mm", "HH:mm", "H:mm:ss", "HH:mm:ss"
    ];

    /// <summary>Parses an MLSD reply body.</summary>
    public static FtpListingParseResult ParseMlsd(string listing, string? basePath = null) =>
        ParseMlsd(SplitLines(listing), basePath);

    /// <summary>Parses MLSD lines (RFC 3659 fact list, space, name).</summary>
    public static FtpListingParseResult ParseMlsd(IEnumerable<string> lines, string? basePath = null)
    {
        ArgumentNullException.ThrowIfNull(lines);
        var entries = new List<FtpListingEntry>();
        var issues = new List<string>();
        var truncated = false;
        var lineNumber = 0;

        foreach (var raw in lines)
        {
            lineNumber++;
            var line = raw.TrimEnd('\r');
            if (line.Length == 0) continue;

            var separator = line.IndexOf(' ');
            if (separator <= 0)
            {
                issues.Add(Describe(lineNumber, line, "missing fact/name separator"));
                continue;
            }

            var facts = line[..separator];
            var rawName = line[(separator + 1)..];
            if (!facts.Contains('=', StringComparison.Ordinal))
            {
                issues.Add(Describe(lineNumber, line, "facts are not key=value pairs"));
                continue;
            }

            string? type = null;
            long? size = null;
            DateTimeOffset? modified = null;
            var invalidSize = false;
            var invalidModified = false;
            foreach (var fact in facts.Split(';', StringSplitOptions.RemoveEmptyEntries))
            {
                var equals = fact.IndexOf('=');
                if (equals <= 0) continue;
                var key = fact[..equals].Trim();
                var value = fact[(equals + 1)..].Trim();
                if (key.Equals("type", StringComparison.OrdinalIgnoreCase)) type = value;
                else if (key.Equals("size", StringComparison.OrdinalIgnoreCase))
                {
                    if (long.TryParse(value, NumberStyles.Integer, CultureInfo.InvariantCulture, out var parsed)
                        && parsed >= 0)
                    {
                        size = parsed;
                    }
                    else
                    {
                        invalidSize = true;
                    }
                }
                else if (key.Equals("modify", StringComparison.OrdinalIgnoreCase))
                {
                    modified = ParseMlsdTimestamp(value);
                    if (modified is null) invalidModified = true;
                }
            }

            if (invalidSize)
            {
                issues.Add(Describe(lineNumber, line, "invalid size fact"));
                continue;
            }
            if (invalidModified)
            {
                issues.Add(Describe(lineNumber, line, "invalid modify fact"));
                continue;
            }

            if (string.IsNullOrEmpty(type))
            {
                issues.Add(Describe(lineNumber, line, "missing type fact"));
                continue;
            }

            var typeLower = type.Trim().ToLowerInvariant();
            if (typeLower is "cdir" or "pdir") continue;
            var isDirectory = typeLower == "dir";
            var isSymlink = typeLower.Contains("slink", StringComparison.Ordinal)
                            || typeLower.Contains("symlink", StringComparison.Ordinal);
            if (!isDirectory && !isSymlink && typeLower != "file" && !typeLower.StartsWith("os.unix=", StringComparison.Ordinal))
            {
                issues.Add(Describe(lineNumber, line, $"unsupported type '{type}'"));
                continue;
            }

            var name = ValidateName(rawName, lineNumber, line, issues);
            if (name is null) continue;

            if (entries.Count >= MaxEntries)
            {
                truncated = true;
                break;
            }

            entries.Add(new FtpListingEntry(name, CombinePath(basePath, name),
                isDirectory, isSymlink, size, modified));
        }

        if (truncated) issues.Add($"Listing entry limit reached ({MaxEntries}).");
        return new FtpListingParseResult(entries, issues, truncated);
    }

    /// <summary>Parses a LIST reply body (Unix or Windows/IIS shape).</summary>
    public static FtpListingParseResult ParseList(string listing, string? basePath = null,
        DateTimeOffset? now = null) =>
        ParseList(SplitLines(listing), basePath, now);

    /// <summary>Parses LIST lines. Unknown shapes are issues, never entries.</summary>
    public static FtpListingParseResult ParseList(IEnumerable<string> lines, string? basePath = null,
        DateTimeOffset? now = null)
    {
        ArgumentNullException.ThrowIfNull(lines);
        var entries = new List<FtpListingEntry>();
        var issues = new List<string>();
        var truncated = false;
        var lineNumber = 0;
        var reference = now ?? DateTimeOffset.UtcNow;

        foreach (var raw in lines)
        {
            lineNumber++;
            var line = raw.TrimEnd('\r');
            if (line.Length == 0) continue;
            if (line.StartsWith("total ", StringComparison.OrdinalIgnoreCase)) continue;

            if (TryParseUnix(line, reference, out var entry, out var unixIssue))
            {
                if (entry is null)
                {
                    if (unixIssue is not null) issues.Add(Describe(lineNumber, line, unixIssue));
                    continue;
                }
                if (entries.Count >= MaxEntries) { truncated = true; break; }
                entries.Add(WithPath(entry, basePath));
                continue;
            }

            if (TryParseWindows(line, out entry, out var windowsIssue))
            {
                if (entry is null)
                {
                    if (windowsIssue is not null) issues.Add(Describe(lineNumber, line, windowsIssue));
                    continue;
                }
                if (entries.Count >= MaxEntries) { truncated = true; break; }
                entries.Add(WithPath(entry, basePath));
                continue;
            }

            issues.Add(Describe(lineNumber, line, "unrecognized LIST entry"));
        }

        if (truncated) issues.Add($"Listing entry limit reached ({MaxEntries}).");
        return new FtpListingParseResult(entries, issues, truncated);
    }

    private static bool TryParseUnix(string line, DateTimeOffset now,
        out FtpListingEntry? entry, out string? issue)
    {
        entry = null;
        issue = null;
        var match = UnixList.Match(line);
        if (!match.Success) return false;

        var kind = match.Groups["kind"].Value[0];
        if (kind is 'b' or 'c' or 'p' or 's')
        {
            issue = $"unsupported Unix entry type '{kind}'";
            return true;
        }

        var name = match.Groups["name"].Value;
        var isSymlink = kind == 'l';
        if (isSymlink)
        {
            var arrow = name.IndexOf(" -> ", StringComparison.Ordinal);
            if (arrow >= 0) name = name[..arrow];
        }

        if (name is "." or "..") return true;

        var cleaned = ValidateName(name, 0, line, new List<string>());
        if (cleaned is null)
        {
            issue = "invalid entry name";
            return true;
        }

        if (!long.TryParse(match.Groups["size"].Value, NumberStyles.Integer,
                CultureInfo.InvariantCulture, out var size) || size < 0)
        {
            issue = "invalid size";
            return true;
        }

        var modified = ParseListTimestamp(match, now, out var timestampIssue);
        if (timestampIssue is not null)
        {
            issue = timestampIssue;
            return true;
        }

        entry = new FtpListingEntry(cleaned, cleaned, kind == 'd', isSymlink, size, modified);
        return true;
    }

    private static bool TryParseWindows(string line,
        out FtpListingEntry? entry, out string? issue)
    {
        entry = null;
        issue = null;
        var match = WindowsList.Match(line);
        if (!match.Success) return false;

        var name = match.Groups["name"].Value;
        if (name is "." or "..") return true;
        var cleaned = ValidateName(name, 0, line, new List<string>());
        if (cleaned is null)
        {
            issue = "invalid entry name";
            return true;
        }
        name = cleaned;

        var sizeText = match.Groups["size"].Value;
        var isDirectory = sizeText.Equals("<DIR>", StringComparison.OrdinalIgnoreCase);
        long? size = null;
        if (!isDirectory)
        {
            if (!long.TryParse(sizeText, NumberStyles.Integer, CultureInfo.InvariantCulture, out var parsed)
                || parsed < 0)
            {
                issue = "invalid size";
                return true;
            }
            size = parsed;
        }

        if (!DateTime.TryParseExact(match.Groups["date"].Value, ListDateFormats,
                CultureInfo.InvariantCulture, DateTimeStyles.None, out var date)
            || !DateTime.TryParseExact(match.Groups["time"].Value.Trim(), ListTimeFormats,
                CultureInfo.InvariantCulture, DateTimeStyles.None, out var time))
        {
            issue = "invalid Windows date/time";
            return true;
        }

        var combined = DateTime.SpecifyKind(date.Date + time.TimeOfDay, DateTimeKind.Utc);
        entry = new FtpListingEntry(name, name, isDirectory, false, size,
            new DateTimeOffset(combined));
        return true;
    }

    private static DateTimeOffset? ParseMlsdTimestamp(string value)
    {
        if (DateTime.TryParseExact(value, "yyyyMMddHHmmss", CultureInfo.InvariantCulture,
                DateTimeStyles.AssumeUniversal | DateTimeStyles.AdjustToUniversal, out var exact))
        {
            return new DateTimeOffset(DateTime.SpecifyKind(exact, DateTimeKind.Utc));
        }

        if (DateTime.TryParseExact(value, "yyyyMMddHHmmss.FFFFFFF", CultureInfo.InvariantCulture,
                DateTimeStyles.AssumeUniversal | DateTimeStyles.AdjustToUniversal, out var fractional))
        {
            return new DateTimeOffset(DateTime.SpecifyKind(fractional, DateTimeKind.Utc));
        }

        return null;
    }

    private static DateTimeOffset? ParseListTimestamp(Match match, DateTimeOffset now, out string? issue)
    {
        issue = null;
        if (!DateTime.TryParseExact(match.Groups["month"].Value, "MMM",
                CultureInfo.InvariantCulture, DateTimeStyles.None, out var month)
            || !int.TryParse(match.Groups["day"].Value, NumberStyles.Integer,
                CultureInfo.InvariantCulture, out var day))
        {
            issue = "invalid Unix date";
            return null;
        }

        var when = match.Groups["when"].Value;
        int year;
        TimeSpan timeOfDay;
        if (when.Contains(':', StringComparison.Ordinal))
        {
            if (!DateTime.TryParseExact(when, ["H:mm", "HH:mm", "H:mm:ss", "HH:mm:ss"],
                    CultureInfo.InvariantCulture, DateTimeStyles.None, out var parsedTime))
            {
                issue = "invalid Unix time";
                return null;
            }
            timeOfDay = parsedTime.TimeOfDay;
            year = now.Year;
        }
        else
        {
            if (!int.TryParse(when, NumberStyles.Integer, CultureInfo.InvariantCulture, out year))
            {
                issue = "invalid Unix year";
                return null;
            }
            timeOfDay = TimeSpan.Zero;
        }

        try
        {
            var value = new DateTime(year, month.Month, day, 0, 0, 0, DateTimeKind.Utc) + timeOfDay;
            if (when.Contains(':', StringComparison.Ordinal) && value > now.UtcDateTime.AddDays(1))
            {
                value = value.AddYears(-1);
            }
            return new DateTimeOffset(value);
        }
        catch (ArgumentOutOfRangeException)
        {
            issue = "invalid Unix date";
            return null;
        }
    }

    private static FtpListingEntry WithPath(FtpListingEntry entry, string? basePath)
        => entry with { Path = CombinePath(basePath, entry.Name) };

    private static string? ValidateName(string raw, int lineNumber, string line, List<string> issues)
    {
        var name = raw.TrimEnd('\r');
        if (name.Length == 0)
        {
            if (lineNumber > 0) issues.Add(Describe(lineNumber, line, "empty name"));
            return null;
        }
        if (name is "." or "..") return null;
        if (name.Length > MaxNameLength)
        {
            if (lineNumber > 0) issues.Add(Describe(lineNumber, line, "name is too long"));
            return null;
        }
        if (name.IndexOfAny(['\0', '\r', '\n', '/', '\\']) >= 0)
        {
            if (lineNumber > 0) issues.Add(Describe(lineNumber, line, "name contains a path or control character"));
            return null;
        }
        return name;
    }

    internal static string CombinePath(string? basePath, string name)
    {
        if (string.IsNullOrEmpty(basePath) || basePath == "/") return "/" + name;
        var normalized = basePath.Replace('\\', '/');
        if (!normalized.StartsWith('/')) normalized = "/" + normalized;
        return normalized.TrimEnd('/') + "/" + name;
    }

    private static string Describe(int lineNumber, string line, string reason)
    {
        var excerpt = line.Length > MaxIssueLineLength ? line[..MaxIssueLineLength] + "…" : line;
        return $"Line {lineNumber}: {reason}: {excerpt}";
    }

    private static IEnumerable<string> SplitLines(string listing)
    {
        using var reader = new StringReader(listing ?? "");
        while (reader.ReadLine() is { } line) yield return line;
    }
}

/// <summary>
/// Lists exactly one FTP directory over the existing control/data channel.
/// MLSD is attempted first; LIST is used only when the server explicitly
/// refuses MLSD with 500, 502 or 504. Directories are returned as entries and
/// are never followed.
/// </summary>
public static class FtpListingClient
{
    private const long MaxListingBytes = 8 * 1024 * 1024;

    public static Task<FtpListingResult> ListAsync(Uri directory,
        FtpCredentials? credentials = null, CancellationToken ct = default) =>
        ListAsync(directory, credentials, null, ct);

    public static async Task<FtpListingResult> ListAsync(Uri directory,
        FtpCredentials? credentials, FtpProxySettings? proxy, CancellationToken ct = default)
    {
        ArgumentNullException.ThrowIfNull(directory);
        if (!FtpProtocol.IsFtp(directory))
            throw new ArgumentException("FTP listing requires an ftp:// URL.", nameof(directory));
        if (directory.Query.Length > 0 || directory.Fragment.Length > 0)
            throw new ArgumentException("FTP listing URL cannot carry a query or fragment.", nameof(directory));

        var path = FtpProtocol.CommandPath(directory);
        var creds = credentials ?? FtpCredentials.Resolve(directory);
        await using var control = await FtpControlConnection.ConnectAsync(directory, creds, proxy, ct);

        FtpDataChannel? channel = null;
        TcpClient? data = null;
        try
        {
            channel = await control.OpenDataChannelAsync(ct);
            var mode = FtpListingMode.Mlsd;
            var reply = await control.SendAsync($"MLSD {path}", ct);
            if (reply.Code is 500 or 502 or 504)
            {
                // The passive listener is useless after a refused command;
                // start a fresh data channel for the documented fallback.
                channel.Dispose();
                channel = await control.OpenDataChannelAsync(ct);
                mode = FtpListingMode.List;
                reply = await control.SendAsync($"LIST {path}", ct);
            }

            if (reply.Code is not (125 or 150))
            {
                var command = mode == FtpListingMode.Mlsd ? "MLSD" : "LIST";
                throw new FtpProtocolException($"FTP {command} failed: {reply.Text}");
            }

            data = await channel.AcceptAsync(ct);
            var listing = await ReadAllAsync(data.GetStream(), ct);
            data.Dispose();
            data = null;
            channel.Dispose();
            channel = null;

            var final = await control.ReadReplyAsync(ct);
            if (final.Code is not (226 or 250))
                throw new FtpProtocolException($"FTP listing transfer failed: {final.Text}");

            var parsed = mode == FtpListingMode.Mlsd
                ? FtpListingParser.ParseMlsd(listing, path)
                : FtpListingParser.ParseList(listing, path);
            return new FtpListingResult(mode, parsed.Entries, parsed.Issues, parsed.Truncated);
        }
        finally
        {
            data?.Dispose();
            channel?.Dispose();
        }
    }

    private static async Task<string> ReadAllAsync(Stream stream, CancellationToken ct)
    {
        using var buffer = new MemoryStream();
        var chunk = new byte[16 * 1024];
        while (true)
        {
            var read = await StreamReadTimeout.ReadWithInactivityTimeoutAsync(stream, chunk, ct);
            if (read == 0) break;
            if (buffer.Length + read > MaxListingBytes)
                throw new FtpProtocolException("FTP listing is too large.");
            buffer.Write(chunk, 0, read);
        }
        return Encoding.UTF8.GetString(buffer.ToArray());
    }
}
