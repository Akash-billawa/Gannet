namespace Gannet.Core.CommandLine;

/// <summary>
/// Parsed representation of IDM standard command-line interface arguments:
///   Gannet.exe /s
///   Gannet.exe /d URL [/p local_path] [/f local_file_name] [/q] [/h] [/n] [/a]
/// Supports Windows-style '/', '-', and '--' prefixes, case-insensitivity, and both
/// whitespace-separated and delimiter-separated key/value pairs (e.g. /p:path or /p=path).
/// Dependent switches are only valid together with /d; violations are reported through
/// <see cref="Errors"/> so the shell can fail closed instead of launching a stray window.
/// </summary>
public sealed class IdmCliArgs
{
    public bool HasCli { get; set; }
    public string? DownloadUrl { get; set; }
    public string? LocalPath { get; set; }
    public string? LocalFileName { get; set; }
    public bool Silent { get; set; }        // /n
    public bool AddToQueue { get; set; }    // /a
    public bool StartQueue { get; set; }    // /s
    public bool ExitOnSuccess { get; set; } // /q
    public bool HangUp { get; set; }        // /h

    /// <summary>Ordered validation failures; empty means the command line is valid.</summary>
    public List<string> Errors { get; } = new();

    public bool IsValid => Errors.Count == 0;

    public static IdmCliArgs Parse(string[]? args)
    {
        var cli = new IdmCliArgs();
        if (args is null || args.Length == 0) return cli;

        var sawDownload = false;
        var sawPath = false;
        var sawFile = false;
        var sawAdd = false;
        var sawHangUp = false;
        var sawSilent = false;
        var sawExit = false;

        for (var i = 0; i < args.Length; i++)
        {
            var raw = args[i]?.Trim();
            if (string.IsNullOrEmpty(raw)) continue;

            if (TryMatchFlag(raw, "d", out var dVal))
            {
                sawDownload = true;
                cli.DownloadUrl = dVal ?? NextArg(args, ref i);
                cli.HasCli = true;
            }
            else if (TryMatchFlag(raw, "p", out var pVal))
            {
                sawPath = true;
                cli.LocalPath = pVal ?? NextArg(args, ref i);
                cli.HasCli = true;
            }
            else if (TryMatchFlag(raw, "f", out var fVal))
            {
                sawFile = true;
                cli.LocalFileName = fVal ?? NextArg(args, ref i);
                cli.HasCli = true;
            }
            else if (TryMatchFlag(raw, "q", out _))
            {
                sawExit = true;
                cli.ExitOnSuccess = true;
                cli.HasCli = true;
            }
            else if (TryMatchFlag(raw, "h", out _))
            {
                sawHangUp = true;
                cli.HangUp = true;
                cli.HasCli = true;
            }
            else if (TryMatchFlag(raw, "n", out _))
            {
                sawSilent = true;
                cli.Silent = true;
                cli.HasCli = true;
            }
            else if (TryMatchFlag(raw, "a", out _))
            {
                sawAdd = true;
                cli.AddToQueue = true;
                cli.HasCli = true;
            }
            else if (TryMatchFlag(raw, "s", out _))
            {
                cli.StartQueue = true;
                cli.HasCli = true;
            }
            else if (IsUnknownSwitch(raw))
            {
                cli.HasCli = true;
                cli.Errors.Add($"Unknown option '{raw}'.");
            }
        }

        if (cli.DownloadUrl is not null) cli.DownloadUrl = StripQuotes(cli.DownloadUrl);
        if (cli.LocalPath is not null) cli.LocalPath = StripQuotes(cli.LocalPath);
        if (cli.LocalFileName is not null) cli.LocalFileName = StripQuotes(cli.LocalFileName);

        if (sawDownload && string.IsNullOrWhiteSpace(cli.DownloadUrl))
        {
            cli.Errors.Add("/d requires a URL.");
        }
        if (sawPath && string.IsNullOrWhiteSpace(cli.LocalPath))
        {
            cli.Errors.Add("/p requires a path.");
        }
        if (sawFile && string.IsNullOrWhiteSpace(cli.LocalFileName))
        {
            cli.Errors.Add("/f requires a file name.");
        }

        if (!sawDownload)
        {
            if (sawAdd) cli.Errors.Add("/a requires /d URL.");
            if (sawHangUp) cli.Errors.Add("/h requires /d URL.");
            if (sawSilent) cli.Errors.Add("/n requires /d URL.");
            if (sawExit) cli.Errors.Add("/q requires /d URL.");
            if (sawFile) cli.Errors.Add("/f requires /d URL.");
            if (sawPath) cli.Errors.Add("/p requires /d URL.");
        }

        return cli;
    }

    private static string? NextArg(string[] args, ref int index)
    {
        if (index + 1 < args.Length && !IsAnyFlag(args[index + 1]))
        {
            return args[++index]?.Trim();
        }
        return null;
    }

    private static bool IsAnyFlag(string? arg)
    {
        if (string.IsNullOrWhiteSpace(arg)) return false;
        var trimmed = arg.Trim();
        if (trimmed.StartsWith('/') || trimmed.StartsWith('-'))
        {
            if (trimmed.Contains("://")) return false;
            return true;
        }
        return false;
    }

    private static bool TryMatchFlag(string arg, string flagName, out string? value)
    {
        value = null;
        if (!arg.StartsWith('/') && !arg.StartsWith('-')) return false;

        var clean = arg.TrimStart('/', '-');
        if (string.Equals(clean, flagName, StringComparison.OrdinalIgnoreCase))
        {
            return true;
        }

        if (clean.StartsWith(flagName + ":", StringComparison.OrdinalIgnoreCase) ||
            clean.StartsWith(flagName + "=", StringComparison.OrdinalIgnoreCase))
        {
            value = clean[(flagName.Length + 1)..];
            return true;
        }

        return false;
    }

    // Unknown switches use the documented Windows '/x' namespace. Double-dash
    // arguments belong to the internal --smoke-* harness and must never be
    // reported as CLI errors.
    private static bool IsUnknownSwitch(string arg) =>
        arg.Length >= 2 && arg[0] == '/' && arg[1] != '/';

    private static string StripQuotes(string text)
    {
        var trimmed = text.Trim();
        if ((trimmed.StartsWith('"') && trimmed.EndsWith('"')) ||
            (trimmed.StartsWith('\'') && trimmed.EndsWith('\'')))
        {
            if (trimmed.Length >= 2) return trimmed[1..^1];
        }
        return trimmed;
    }
}
