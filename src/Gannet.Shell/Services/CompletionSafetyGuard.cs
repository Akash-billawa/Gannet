using System.Diagnostics;
using System.IO;
using Gannet.Core.Processes;

namespace Gannet.Shell.Services;

/// <summary>
/// WP-M4 / REQ-UX-107: safe completion defaults. Opening a folder is always the
/// safe primary action; launching a downloaded executable requires an explicit,
/// plain-English confirmation with Cancel as the safe default.
/// </summary>
public static class CompletionSafetyGuard
{
    private static readonly HashSet<string> DangerousExtensions = new(StringComparer.OrdinalIgnoreCase)
    {
        ".exe", ".msi", ".msix", ".bat", ".cmd", ".ps1", ".vbs", ".vbe", ".js", ".jse",
        ".wsf", ".wsh", ".scr", ".com", ".hta", ".reg", ".lnk", ".cpl", ".jar"
    };

    public const string ExecutableWarning =
        "This file is an executable program downloaded from the internet. " +
        "Only open it if you trust where it came from.";

    public static bool RequiresExecutableWarning(string? filePath)
    {
        if (string.IsNullOrWhiteSpace(filePath)) return false;
        var ext = Path.GetExtension(filePath);
        return ext.Length > 0 && DangerousExtensions.Contains(ext);
    }

    /// <summary>Explorer /select — highlights the file; never executes it.</summary>
    public static ProcessStartInfo OpenFolderSelect(string filePath)
        => SafeChildWorkingDirectory.Apply(
            new ProcessStartInfo("explorer.exe", $"/select,\"{filePath}\"") { UseShellExecute = true },
            Path.GetDirectoryName(filePath));
}
