using Microsoft.Win32;

namespace Gannet.Core.Networking;

/// <summary>What the machine's per-user proxy configuration currently says.</summary>
public sealed record SystemProxySettings(bool Enabled, string Http, string Https, string Ftp, string Socks)
{
    public static readonly SystemProxySettings None = new(false, "", "", "", "");
}

/// <summary>
/// Reads the per-user Windows proxy settings that Edge and Chrome use
/// (HKCU\Software\Microsoft\Windows\CurrentVersion\Internet Settings).
/// Gannet only reads them: nothing here writes to the registry.
/// </summary>
public static class SystemProxyReader
{
    private const string SettingsKey =
        @"Software\Microsoft\Windows\CurrentVersion\Internet Settings";

    public static SystemProxySettings Read()
    {
        // The registry API is Windows-only; other platforms report no proxy.
        if (!OperatingSystem.IsWindows()) return SystemProxySettings.None;
        try
        {
            using var key = Registry.CurrentUser.OpenSubKey(SettingsKey);
            if (key is null) return SystemProxySettings.None;
            var enabled = key.GetValue("ProxyEnable") is int flag && flag == 1;
            var server = key.GetValue("ProxyServer") as string ?? "";
            if (!enabled || string.IsNullOrWhiteSpace(server)) return SystemProxySettings.None;

            // Either "host:port" for the HTTP proxy, or
            // "http=1.2.3.4:8080;ftp=...;socks=...".
            string http = "", https = "", ftp = "", socks = "";
            if (server.Contains('=', StringComparison.Ordinal))
            {
                foreach (var part in server.Split(';', StringSplitOptions.RemoveEmptyEntries))
                {
                    var eq = part.IndexOf('=', StringComparison.Ordinal);
                    if (eq <= 0) continue;
                    var kind = part[..eq].Trim().ToLowerInvariant();
                    var value = part[(eq + 1)..].Trim();
                    switch (kind)
                    {
                        case "http": http = value; break;
                        case "https": https = value; break;
                        case "ftp": ftp = value; break;
                        case "socks": socks = value; break;
                    }
                }
            }
            else
            {
                http = server.Trim();
            }

            https = string.IsNullOrEmpty(https) ? http : https;
            return new SystemProxySettings(true, http, https, string.IsNullOrEmpty(ftp) ? http : ftp, socks);
        }
        catch (Exception)
        {
            return SystemProxySettings.None;
        }
    }
}
