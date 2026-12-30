namespace Gannet.Shell;

internal static class StartupLogArgs
{
    private static readonly string[] SensitiveSubstrings =
    [
        "pass", "passwd", "pwd", "token", "secret", "key", "cookie"
    ];

    internal static string Mask(IEnumerable<string> args)
    {
        if (args is null) return string.Empty;
        var list = args as IList<string> ?? args.ToList();
        var output = new List<string>(list.Count);
        for (var i = 0; i < list.Count; i++)
        {
            var token = list[i];
            if (string.Equals(token, "--smoke-auth", StringComparison.OrdinalIgnoreCase))
            {
                output.Add(token);
                if (i + 1 < list.Count && !list[i + 1].StartsWith("--", StringComparison.Ordinal))
                {
                    output.Add(list[++i]);
                    if (i + 1 < list.Count && !list[i + 1].StartsWith("--", StringComparison.Ordinal))
                    {
                        i++;
                        output.Add("***");
                    }
                }
                continue;
            }
            output.Add(token);
            if (IsSensitiveSwitch(token)
                && i + 1 < list.Count
                && !list[i + 1].StartsWith("--", StringComparison.Ordinal))
            {
                i++;
                output.Add("***");
            }
        }
        return string.Join(" ", output);
    }

    private static bool IsSensitiveSwitch(string token)
    {
        if (!token.StartsWith("-", StringComparison.Ordinal)) return false;
        var lower = token.ToLowerInvariant();
        foreach (var needle in SensitiveSubstrings)
        {
            if (lower.Contains(needle, StringComparison.Ordinal)) return true;
        }
        return false;
    }
}
