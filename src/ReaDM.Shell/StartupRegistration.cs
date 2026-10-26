using System.IO;
using System.Reflection;
using Microsoft.Win32;

namespace ReaDM.Shell;

internal static class StartupRegistration
{
    private const string RunKeyPath = @"Software\Microsoft\Windows\CurrentVersion\Run";
    private const string RunValueName = "ReaDM";

    public static bool IsEnabled(bool fallback = false)
    {
        try
        {
            using var key = Registry.CurrentUser.OpenSubKey(RunKeyPath);
            return key?.GetValue(RunValueName) is string value && !string.IsNullOrWhiteSpace(value);
        }
        catch
        {
            return fallback;
        }
    }

    public static bool TrySetEnabled(bool enabled, out string error)
    {
        error = "";
        try
        {
            using var key = Registry.CurrentUser.CreateSubKey(RunKeyPath, writable: true);
            if (key is null)
            {
                error = "The Windows startup registry key could not be opened.";
                return false;
            }

            if (!enabled)
            {
                key.DeleteValue(RunValueName, throwOnMissingValue: false);
                return true;
            }

            var command = BuildCommand();
            if (command is null)
            {
                error = "The ReaDM executable path could not be determined.";
                return false;
            }

            key.SetValue(RunValueName, command, RegistryValueKind.String);
            return true;
        }
        catch (Exception ex)
        {
            error = ex.Message;
            return false;
        }
    }

    private static string? BuildCommand()
    {
        var process = Environment.ProcessPath;
        if (string.IsNullOrWhiteSpace(process)) return null;

        if (string.Equals(Path.GetFileName(process), "dotnet.exe", StringComparison.OrdinalIgnoreCase))
        {
            var entry = Assembly.GetEntryAssembly()?.Location;
            return string.IsNullOrWhiteSpace(entry) ? null : $"\"{process}\" \"{entry}\"";
        }

        return $"\"{process}\"";
    }
}
