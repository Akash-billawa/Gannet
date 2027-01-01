using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Text.Json;
using Gannet.Core.Processes;

namespace Gannet.Core.Engine;

// TASK 0.48 (Feature F7 / B5, spec page 6 — "Capability probe ... record its
// version and enabled features and which values it accepts"): the ONE-TIME
// bundled aria2c.exe startup capability probe.
//
// The bundled binary engine has no RPC until first spawn, and aria2 does not
// reliably answer capability questions before the job starts. We therefore
// interrogate the binary directly at first launch (or whenever it changes):
//   aria2c.exe --help=file-allocation  -> the token list it accepts
//   aria2c.exe --version               -> version + enabled features
// The result is recorded to <profileRoot>\engine-capabilities.json, keyed by
// sha256(file-bytes) + file length + last-write UTC, so a replaced or
// upgraded bundled binary is re-probed automatically, and a normal run costs
// exactly one cached read.
//
// Failure contract (never throw): an unusable/failed probe degrades to the
// SAFE capability set (["none", "prealloc"], no features, version "unknown") —
// every "falloc"/"trunc" choice the UI would hide stays hidden, and the
// option builder clamps those modes to "none". aria2 never gets an option it
// does not accept.

public sealed record Aria2EngineCapabilities(
    string BinaryPath,
    string BinarySha256,
    long FileLength,
    DateTime LastWriteUtc,
    string Version,
    IReadOnlyList<string> EnabledFeatures,
    IReadOnlyList<string> SupportedFileAllocationValues,
    DateTime ProbedAtUtc)
{
    public bool SupportsFileAllocation(string value)
        => SupportedFileAllocationValues.Any(v => string.Equals(v, value, StringComparison.OrdinalIgnoreCase));
}

// JSON serialization DTO (System.Text.Json; camelCase, ignoring nulls).
public sealed class Aria2EngineCapabilitiesDto
{
    public string? BinaryPath { get; set; }
    public string? BinarySha256 { get; set; }
    public long? FileLength { get; set; }
    public DateTime? LastWriteUtc { get; set; }
    public string? Version { get; set; }
    public List<string>? EnabledFeatures { get; set; }
    public List<string>? SupportedFileAllocationValues { get; set; }
    public DateTime? ProbedAtUtc { get; set; }

    public Aria2EngineCapabilities ToCapabilities() => new(
        BinaryPath ?? string.Empty,
        BinarySha256 ?? string.Empty,
        FileLength ?? 0,
        LastWriteUtc ?? DateTime.MinValue,
        Version ?? "unknown",
        EnabledFeatures ?? new List<string>(),
        SupportedFileAllocationValues ?? new List<string> { "none", "prealloc" },
        ProbedAtUtc ?? DateTime.MinValue);
}

public static class Aria2CapabilityProbe
{
    public const string CapabilitiesFileName = "engine-capabilities.json";

    // The never-rejects substring list: even a toolchain missing fallocate only
    // ever risks the two most-portable choices.
    public static readonly IReadOnlyList<string> SafeFallbackValues = new[] { "none", "prealloc" };

    // ---- Parsers (pure, pinned by unit tests) -----------------------------

    // Extracts the token list from the "Possible Values:" line of
    // --help=file-allocation output. Recognises none/prealloc/trunc/falloc
    // anywhere from the first "Possible Values:" to the next blank line
    // (handles wrapped MinGW help text). On anything else/empty, falls back
    // to the safe set.
    public static IReadOnlyList<string> ParseFileAllocationHelpOutput(string? stdout)
    {
        var known = new[] { "none", "prealloc", "trunc", "falloc" };
        if (string.IsNullOrWhiteSpace(stdout)) return SafeFallbackValues;
        var idx = stdout.IndexOf("Possible Values", StringComparison.OrdinalIgnoreCase);
        if (idx < 0) return SafeFallbackValues;
        var segment = stdout[idx..];
        // Cut any parenthetical annotation ("(or omitting falloc / trunc on
        // builds compiled without fallocate...)") and any line containing the
        // next option block - the token list ends before the comment opens.
        var paren = segment.IndexOf('(');
        if (paren >= 0) segment = segment[..paren];
        var end = segment.Length;
        var blankLine = segment.IndexOf("\n\n", StringComparison.Ordinal);
        if (blankLine > 0) end = blankLine;
        segment = segment[..end];
        var found = new List<string>(4);
        foreach (var token in known)
        {
            // word-boundary search, case-insensitive
            var start = 0;
            while (true)
            {
                var hit = segment.IndexOf(token, start, StringComparison.OrdinalIgnoreCase);
                if (hit < 0) break;
                var beforeOk = hit == 0 || !char.IsLetterOrDigit(segment[hit - 1]);
                var after = hit + token.Length;
                var afterOk = after >= segment.Length || !char.IsLetterOrDigit(segment[after]);
                if (beforeOk && afterOk) found.Add(token);
                start = hit + token.Length;
            }
        }
        if (found.Count == 0) return SafeFallbackValues;
        return found.Distinct(StringComparer.Ordinal).ToList();
    }

    // Extracts version and enabled-features from `aria2c.exe --version`.
    public static (string Version, IReadOnlyList<string> EnabledFeatures) ParseVersionOutput(string? stdout)
    {
        if (string.IsNullOrWhiteSpace(stdout)) return ("unknown", Array.Empty<string>());
        var version = "unknown";
        {
            var marker = "aria2 version ";
            var i = stdout.IndexOf(marker, StringComparison.OrdinalIgnoreCase);
            if (i >= 0)
            {
                var start = i + marker.Length;
                var end = start;
                while (end < stdout.Length && (char.IsLetterOrDigit(stdout[end]) || stdout[end] is '.' or '-')) end++;
                var trimmed = stdout[start..end].Trim();
                version = trimmed.Length > 0 ? trimmed : "unknown";
            }
        }
        var features = new List<string>();
        var feat = stdout.IndexOf("Enabled Features:", StringComparison.OrdinalIgnoreCase);
        if (feat >= 0)
        {
            var start = feat + "Enabled Features:".Length;
            var end = stdout.IndexOf('\n', start);
            if (end < 0) end = stdout.Length;
            foreach (var piece in stdout[start..end].Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries))
            {
                var trimmed = piece.Trim();
                if (trimmed.Length > 0) features.Add(trimmed);
            }
        }
        return (version, features);
    }

    // ---- Probe orchestration ------------------------------------------------

    public static DateTime CacheLeaseUtc
    {
        get
        {
            try { return DateTime.UtcNow; } catch { return DateTime.MinValue; }
        }
    }

    // Binary identity for the cache: sha256 + size + last-write-Utc.
    public static (string Sha256, long Length, DateTime LastWriteUtc) ComputeBinaryKey(string path)
    {
        ArgumentNullException.ThrowIfNull(path);
        var fi = new FileInfo(path);
        byte[] hash;
        using (var sha = System.Security.Cryptography.SHA256.Create())
        using (var stream = fi.OpenRead())
        {
            hash = sha.ComputeHash(stream);
        }
        return (Convert.ToHexString(hash).ToLowerInvariant(), fi.Length, fi.LastWriteTimeUtc);
    }

    public static string CapabilitiesFilePath(string profileRoot)
        => Path.Combine(profileRoot, CapabilitiesFileName);

    // Load a persisted probe iff it matches the current binary key.
    public static Aria2EngineCapabilities? LoadCached(string aria2cExePath, string profileRoot)
    {
        try
        {
            if (string.IsNullOrWhiteSpace(aria2cExePath) || !File.Exists(aria2cExePath)) return null;
            var file = CapabilitiesFilePath(profileRoot);
            if (!File.Exists(file)) return null;
            var dto = JsonSerializer.Deserialize<Aria2EngineCapabilitiesDto>(File.ReadAllText(file));
            if (dto is null) return null;
            var cap = dto.ToCapabilities();
            var key = ComputeBinaryKey(aria2cExePath);
            if (!string.Equals(cap.BinarySha256, key.Sha256, StringComparison.OrdinalIgnoreCase)) return null;
            if (cap.FileLength != key.Length) return null;
            // mtime drift alone does NOT invalidate: content is the source of truth.
            return cap;
        }
        catch
        {
            return null;
        }
    }

    public static void Save(Aria2EngineCapabilities capabilities, string profileRoot)
    {
        try
        {
            var dto = new Aria2EngineCapabilitiesDto
            {
                BinaryPath = Path.GetFullPath(capabilities.BinaryPath),
                BinarySha256 = capabilities.BinarySha256,
                FileLength = capabilities.FileLength,
                LastWriteUtc = capabilities.LastWriteUtc,
                Version = capabilities.Version,
                EnabledFeatures = capabilities.EnabledFeatures.ToList(),
                SupportedFileAllocationValues = capabilities.SupportedFileAllocationValues.ToList(),
                ProbedAtUtc = capabilities.ProbedAtUtc
            };
            var json = JsonSerializer.Serialize(dto, new JsonSerializerOptions { WriteIndented = true });
            Directory.CreateDirectory(profileRoot);
            File.WriteAllText(CapabilitiesFilePath(profileRoot), json);
        }
        catch { /* cache write is best-effort */ }
    }

    private static (int ExitCode, string StdOut, string StdErr) RunHiddenProcess(string fileName, string arguments, int timeoutMs)
    {
        var psi = SafeChildWorkingDirectory.Apply(new ProcessStartInfo
        {
            FileName = fileName,
            Arguments = arguments,
            UseShellExecute = false,
            RedirectStandardOutput = true,
            RedirectStandardError = true,
            CreateNoWindow = true,
            WindowStyle = ProcessWindowStyle.Hidden
        });
        using var process = Process.Start(psi);
        if (process is null) return (-1, string.Empty, "process start failed");
        var stdoutTask = process.StandardOutput.ReadToEndAsync();
        var stderrTask = process.StandardError.ReadToEndAsync();
        if (!process.WaitForExit(timeoutMs))
        {
            try { process.Kill(); } catch { }
            return (-1, string.Empty, "process timed out");
        }
        return (process.ExitCode, stdoutTask.GetAwaiter().GetResult() ?? string.Empty, stderrTask.GetAwaiter().GetResult() ?? string.Empty);
    }

    // One-shot probe against the binary. Never throws.
    public static Aria2EngineCapabilities Probe(string aria2cExePath)
    {
        try
        {
            var key = ComputeBinaryKey(aria2cExePath);
            var help = RunHiddenProcess(aria2cExePath, "--help=file-allocation", 5000);
            var versionRun = RunHiddenProcess(aria2cExePath, "--version", 5000);
            var (version, features) = ParseVersionOutput(versionRun.StdOut);
            var values = ParseFileAllocationHelpOutput(help.StdOut);
            return new Aria2EngineCapabilities(
                Path.GetFullPath(aria2cExePath),
                key.Sha256,
                key.Length,
                key.LastWriteUtc,
                version,
                features,
                values,
                CacheLeaseUtc);
        }
        catch
        {
            try { var k = ComputeBinaryKey(aria2cExePath); return new Aria2EngineCapabilities(Path.GetFullPath(aria2cExePath), k.Sha256, k.Length, k.LastWriteUtc, "unknown", Array.Empty<string>(), SafeFallbackValues, CacheLeaseUtc); }
            catch { return new Aria2EngineCapabilities(aria2cExePath ?? string.Empty, string.Empty, 0, DateTime.MinValue, "unknown", Array.Empty<string>(), SafeFallbackValues, CacheLeaseUtc); }
        }
    }

    // The one entry point the app calls: cached-or-probe, never throws, never
    // spawns more than the caller needs.
    public static (Aria2EngineCapabilities Capabilities, string Source) ProbeOrLoadCached(string aria2cExePath, string profileRoot)
    {
        var cached = LoadCached(aria2cExePath, profileRoot);
        if (cached is not null) return (cached, "cached");
        var probed = Probe(aria2cExePath);
        Save(probed, profileRoot);
        return (probed, probed.Version == "unknown" ? "fallback" : "probed");
    }
}

