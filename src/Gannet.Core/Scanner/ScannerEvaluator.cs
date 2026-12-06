using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;

namespace Gannet.Core.Scanner;

// TASK 0.90 (F24, §2.2/§2.5 / AD-90-04): pure command validation, exit-code
// mapping and threat-name parsing. No process is started here.
public static class ScannerEvaluator
{
    private static readonly char[] Forbidden = { '&', '|', ';', '<', '>' };

    // AD-90-04: allowlist tokens {path}/{file}; reject only chaining/redirection
    // metacharacters. Backslash and braces are allowed (Windows paths/placeholders).
    public static CommandValidation ValidateCommand(string? template)
    {
        if (string.IsNullOrWhiteSpace(template))
            return new CommandValidation(false, Array.Empty<string>(), "empty-command");
        if (template.IndexOfAny(Forbidden) >= 0)
            return new CommandValidation(false, Array.Empty<string>(), "forbidden-metacharacter");
        var tokens = template.Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries);
        if (tokens.Length == 0)
            return new CommandValidation(false, Array.Empty<string>(), "no-tokens");
        foreach (var token in tokens)
        {
            var cleaned = token.Replace("{path}", "").Replace("{file}", "");
            if (cleaned.IndexOfAny(Forbidden) >= 0)
                return new CommandValidation(false, Array.Empty<string>(), "forbidden-metacharacter");
        }
        return new CommandValidation(true, tokens, "valid");
    }

    // Concrete argument list for ProcessStartInfo.ArgumentList (no shell).
    public static IReadOnlyList<string> Substitute(
        CommandValidation validation, string filePath)
    {
        if (!validation.Valid) return Array.Empty<string>();
        var file = Path.GetFileName(filePath);
        return validation.Tokens
            .Select(t => t.Replace("{path}", filePath).Replace("{file}", file))
            .ToArray();
    }

    // Exit-code semantics are spec-supplied (no repo documentation): 0 clean,
    // 2 threats found, other error. Unknown is never treated as clean.
    public static ScanResult MapExitCode(int exitCode)
        => exitCode switch
        {
            0 => ScanResult.Clean,
            2 => ScanResult.ThreatDetected,
            _ => ScanResult.Error
        };

    public static IReadOnlyList<string> ParseThreatNames(string? stdout)
    {
        if (string.IsNullOrWhiteSpace(stdout)) return Array.Empty<string>();
        return stdout.Split(new[] { '\r', '\n' }, StringSplitOptions.RemoveEmptyEntries)
            .Where(line => line.IndexOf("threat", StringComparison.OrdinalIgnoreCase) >= 0
                || line.IndexOf("malware", StringComparison.OrdinalIgnoreCase) >= 0
                || line.IndexOf("virus", StringComparison.OrdinalIgnoreCase) >= 0)
            .Select(line => line.Trim())
            .Distinct(StringComparer.OrdinalIgnoreCase)
            .ToArray();
    }

    public static ScanObservation Timeout(string torrentId, string filePath, DateTimeOffset now)
        => new(torrentId, filePath, ScanResult.Unknown, -1, Array.Empty<string>(), now);

    public static ScanObservation FromProcess(
        string torrentId, string filePath, int exitCode, string? stdout, DateTimeOffset now)
    {
        var result = MapExitCode(exitCode);
        var names = result == ScanResult.ThreatDetected ? ParseThreatNames(stdout) : Array.Empty<string>();
        return new ScanObservation(torrentId, filePath, result, exitCode, names, now);
    }
}
