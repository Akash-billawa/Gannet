using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using Microsoft.Win32;

namespace Gannet.Installer
{
    public sealed record LegacyCleanupPlan(
        bool ShouldRun,
        string LegacyRoot,
        string LegacyShellExe,
        string NewInstallRoot,
        string RunValueName,
        string UninstallKeyName,
        string StartMenuDir,
        string DesktopLnk,
        IReadOnlyList<string> Reasons);

    public static class LegacyCleanup
    {
        private const string RunKeyName = @"Software\Microsoft\Windows\CurrentVersion\Run";
        private static readonly string[] LegacyProcessNames = { "ReaDM.Shell", "ReaDM.Host" };

        public const string LegacyRunValueName = "ReaDM";
        public const string LegacyUninstallKeyName = @"Software\Microsoft\Windows\CurrentVersion\Uninstall\ReaDM";

        public static string LegacyInstallRoot =>
            Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "Programs", "ReaDM");

        public static string LegacyShellExe =>
            Path.Combine(LegacyInstallRoot, "app", "ReaDM.Shell.exe");

        public static string LegacyStartMenuDir =>
            Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.StartMenu), "Programs", "ReaDM");

        public static string LegacyDesktopLnk =>
            Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.DesktopDirectory), "ReaDM.lnk");

        public static LegacyCleanupPlan BuildPlan(
            string newInstallRoot,
            Func<string, bool> fileExists = null,
            Func<string, bool> dirExists = null,
            Func<string, bool> isReparsePoint = null)
        {
            fileExists ??= File.Exists;
            dirExists ??= Directory.Exists;
            isReparsePoint ??= IsReparsePointDefault;

            var legacyRoot = LegacyInstallRoot;
            var legacyShellExe = LegacyShellExe;
            var startMenuDir = LegacyStartMenuDir;
            var desktopLnk = LegacyDesktopLnk;
            var reasons = new List<string>();

            if (string.IsNullOrWhiteSpace(newInstallRoot))
            {
                reasons.Add("New install root is missing or empty.");
            }

            if (!fileExists(legacyShellExe))
            {
                reasons.Add("Legacy shell executable not found: " + legacyShellExe);
            }

            if (!string.IsNullOrWhiteSpace(newInstallRoot))
            {
                try
                {
                    var legacyNorm = NormalizeDir(legacyRoot);
                    var newNorm = NormalizeDir(newInstallRoot);

                    if (string.Equals(newNorm, legacyNorm, StringComparison.OrdinalIgnoreCase))
                    {
                        reasons.Add("New install root equals legacy install root.");
                    }
                    else if (IsUnderDir(newNorm, legacyNorm))
                    {
                        reasons.Add("New install root is nested under legacy install root.");
                    }
                    else if (IsUnderDir(legacyNorm, newNorm))
                    {
                        reasons.Add("Legacy install root is nested under new install root.");
                    }

                    if (dirExists(newNorm) && isReparsePoint(newNorm))
                    {
                        reasons.Add("New install root is a reparse point.");
                    }
                }
                catch (Exception ex)
                {
                    reasons.Add("Invalid new install root path: " + ex.Message);
                }
            }

            if (isReparsePoint(legacyRoot))
            {
                reasons.Add("Legacy install root is a reparse point.");
            }

            return new LegacyCleanupPlan(
                ShouldRun: reasons.Count == 0,
                LegacyRoot: legacyRoot,
                LegacyShellExe: legacyShellExe,
                NewInstallRoot: newInstallRoot,
                RunValueName: LegacyRunValueName,
                UninstallKeyName: LegacyUninstallKeyName,
                StartMenuDir: startMenuDir,
                DesktopLnk: desktopLnk,
                Reasons: reasons.AsReadOnly());
        }

        public static void Apply(LegacyCleanupPlan plan, List<string> log)
        {
            log ??= new List<string>();
            if (plan == null)
            {
                log.Add("legacy-cleanup: refused: plan is null");
                return;
            }

            if (!plan.ShouldRun)
            {
                if (plan.Reasons == null || plan.Reasons.Count == 0)
                {
                    log.Add("legacy-cleanup: refused");
                }
                else
                {
                    foreach (var reason in plan.Reasons)
                        log.Add("legacy-cleanup: refused: " + reason);
                }
                return;
            }

            if (!string.Equals(plan.RunValueName, LegacyRunValueName, StringComparison.OrdinalIgnoreCase)
                || !string.Equals(plan.UninstallKeyName, LegacyUninstallKeyName, StringComparison.OrdinalIgnoreCase)
                || !string.Equals(NormalizeDir(plan.LegacyRoot), NormalizeDir(LegacyInstallRoot), StringComparison.OrdinalIgnoreCase))
            {
                log.Add("legacy-cleanup: refused: plan targets do not match legacy constants");
                return;
            }

            log.Add("legacy-cleanup: start " + plan.LegacyRoot);

            StopLegacyProcesses(plan.LegacyRoot, log);
            RemoveRegistryEntries(plan.RunValueName, plan.UninstallKeyName, log);
            RemoveShortcuts(plan.StartMenuDir, plan.DesktopLnk, log);
            RemoveLegacyDirectory(plan.LegacyRoot, plan.LegacyShellExe, log);

            log.Add("legacy-cleanup: done");
        }

        public static void RemoveLegacy(List<string> log) => Apply(BuildPlan(InstallerOps.InstallRoot), log);

        private static void StopLegacyProcesses(string legacyRoot, List<string> log)
        {
            try
            {
                var rootPrefix = NormalizeDir(legacyRoot) + Path.DirectorySeparatorChar;
                int stopped = 0;

                foreach (var procName in LegacyProcessNames)
                {
                    foreach (var proc in Process.GetProcessesByName(procName))
                    {
                        try
                        {
                            var modPath = proc.MainModule?.FileName;
                            if (string.IsNullOrEmpty(modPath))
                                continue;

                            var fullModPath = Path.GetFullPath(modPath);
                            if (!fullModPath.StartsWith(rootPrefix, StringComparison.OrdinalIgnoreCase))
                                continue;

                            if (proc.CloseMainWindow())
                                proc.WaitForExit(1500);

                            if (!proc.HasExited)
                            {
                                proc.Kill(entireProcessTree: true);
                                proc.WaitForExit(1500);
                            }

                            stopped++;
                        }
                        catch
                        {
                            // Ignore inaccessible or already-exited processes.
                        }
                        finally
                        {
                            proc.Dispose();
                        }
                    }
                }

                log.Add(stopped > 0
                    ? "legacy-cleanup: processes stopped (" + stopped + ")"
                    : "legacy-cleanup: processes omitted (none running)");
            }
            catch (Exception ex)
            {
                log.Add("legacy-cleanup: processes failed: " + ex.Message);
            }
        }

        private static void RemoveRegistryEntries(string runValueName, string uninstallKeyName, List<string> log)
        {
            try
            {
                bool runDeleted = false;
                using (var runKey = Registry.CurrentUser.OpenSubKey(RunKeyName, writable: true))
                {
                    if (runKey != null && runKey.GetValue(runValueName) != null)
                    {
                        runKey.DeleteValue(runValueName, throwOnMissingValue: false);
                        runDeleted = true;
                    }
                }

                bool uninstallDeleted = false;
                using (var uninstallKey = Registry.CurrentUser.OpenSubKey(uninstallKeyName, writable: false))
                {
                    uninstallDeleted = uninstallKey != null;
                }
                Registry.CurrentUser.DeleteSubKeyTree(uninstallKeyName, throwOnMissingSubKey: false);

                log.Add("legacy-cleanup: registry "
                    + (runDeleted ? "run removed" : "run omitted")
                    + ", "
                    + (uninstallDeleted ? "uninstall removed" : "uninstall omitted"));
            }
            catch (Exception ex)
            {
                log.Add("legacy-cleanup: registry failed: " + ex.Message);
            }
        }

        private static void RemoveShortcuts(string startMenuDir, string desktopLnk, List<string> log)
        {
            try
            {
                if (Directory.Exists(startMenuDir))
                {
                    if (TryIsReparsePoint(startMenuDir, out var isReparse) && !isReparse)
                    {
                        Directory.Delete(startMenuDir, recursive: true);
                        log.Add("legacy-cleanup: start-menu removed: " + startMenuDir);
                    }
                    else
                    {
                        log.Add("legacy-cleanup: start-menu omitted (reparse point or unreadable attributes): " + startMenuDir);
                    }
                }
                else
                {
                    log.Add("legacy-cleanup: start-menu omitted (not found)");
                }
            }
            catch (Exception ex)
            {
                log.Add("legacy-cleanup: start-menu failed: " + ex.Message);
            }

            try
            {
                if (File.Exists(desktopLnk))
                {
                    File.Delete(desktopLnk);
                    log.Add("legacy-cleanup: desktop-shortcut removed: " + desktopLnk);
                }
                else
                {
                    log.Add("legacy-cleanup: desktop-shortcut omitted (not found)");
                }
            }
            catch (Exception ex)
            {
                log.Add("legacy-cleanup: desktop-shortcut failed: " + ex.Message);
            }
        }

        private static void RemoveLegacyDirectory(string legacyRoot, string legacyShellExe, List<string> log)
        {
            try
            {
                if (!Directory.Exists(legacyRoot))
                {
                    log.Add("legacy-cleanup: install-dir omitted (not found)");
                    return;
                }

                if (!File.Exists(legacyShellExe))
                {
                    log.Add("legacy-cleanup: install-dir omitted (legacy shell exe missing)");
                    return;
                }

                if (!TryIsReparsePoint(legacyRoot, out var isReparse) || isReparse)
                {
                    log.Add("legacy-cleanup: install-dir omitted (reparse point or unreadable attributes)");
                    return;
                }

                Directory.Delete(legacyRoot, recursive: true);
                log.Add("legacy-cleanup: install-dir removed: " + legacyRoot);
            }
            catch (Exception ex)
            {
                log.Add("legacy-cleanup: install-dir failed: " + ex.Message);
            }
        }

        private static string NormalizeDir(string path) =>
            Path.GetFullPath(path).TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar);

        private static bool IsUnderDir(string candidate, string parent) =>
            candidate.StartsWith(parent + Path.DirectorySeparatorChar, StringComparison.OrdinalIgnoreCase);

        private static bool IsReparsePointDefault(string path)
        {
            try
            {
                return (File.GetAttributes(path) & FileAttributes.ReparsePoint) != 0;
            }
            catch
            {
                return false;
            }
        }

        private static bool TryIsReparsePoint(string path, out bool isReparse)
        {
            try
            {
                isReparse = (File.GetAttributes(path) & FileAttributes.ReparsePoint) != 0;
                return true;
            }
            catch
            {
                isReparse = false;
                return false;
            }
        }
    }
}
