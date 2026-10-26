namespace ReaDM.Core.CommandLine;

/// <summary>
/// Parsed representation of IDM standard command-line interface arguments:
///   ReaDM.exe /s
///   ReaDM.exe /d URL [/p local_path] [/f local_file_name] [/q] [/h] [/n] [/a]
/// Supports Windows-style '/', '-', and '--' prefixes, case-insensitivity, and both
/// whitespace-separated and delimiter-separated key/value pairs (e.g. /p:path or /p=path).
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

    public static IdmCliArgs Parse(string[]? args)
    {
        var cli = new IdmCliArgs();
        if (args is null || args.Length == 0) return cli;

        for (var i = 0; i < args.Length; i++)
        {
            var raw = args[i]?.Trim();
            if (string.IsNullOrEmpty(raw)) continue;

            if (TryMatchFlag(raw, "d", out var dVal))
            {
                cli.DownloadUrl = dVal ?? NextArg(args, ref i);
                cli.HasCli = true;
            }
            else if (TryMatchFlag(raw, "p", out var pVal))
            {
                cli.LocalPath = pVal ?? NextArg(args, ref i);
                cli.HasCli = true;
            }
            else if (TryMatchFlag(raw, "f", out var fVal))
            {
                cli.LocalFileName = fVal ?? NextArg(args, ref i);
                cli.HasCli = true;
            }
            else if (TryMatchFlag(raw, "q", out _))
            {
                cli.ExitOnSuccess = true;
                cli.HasCli = true;
            }
            else if (TryMatchFlag(raw, "h", out _))
            {
                cli.HangUp = true;
                cli.HasCli = true;
            }
            else if (TryMatchFlag(raw, "n", out _))
            {
                cli.Silent = true;
                cli.HasCli = true;
            }
            else if (TryMatchFlag(raw, "a", out _))
            {
                cli.AddToQueue = true;
                cli.HasCli = true;
            }
            else if (TryMatchFlag(raw, "s", out _))
            {
                cli.StartQueue = true;
                cli.HasCli = true;
            }
        }

        if (cli.DownloadUrl is not null) cli.DownloadUrl = StripQuotes(cli.DownloadUrl);
        if (cli.LocalPath is not null) cli.LocalPath = StripQuotes(cli.LocalPath);
        if (cli.LocalFileName is not null) cli.LocalFileName = StripQuotes(cli.LocalFileName);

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
