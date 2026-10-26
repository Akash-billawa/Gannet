using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.IO.Compression;
using System.Reflection;
using System.Text.Json;
using System.Text.Json.Serialization;
using Microsoft.Win32;

namespace ReaDM.Installer
{
    internal static class InstallerOps
    {
        public static string InstallRoot { get { return Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "Programs", "ReaDM"); } }
        public static string ShellDir { get { return Path.Combine(InstallRoot, "app"); } }
        public static string HostDir { get { return Path.Combine(InstallRoot, "host"); } }
        public static string DataRoot { get { return Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "ReaDM"); } }
        public static string ManifestPath { get { return Path.Combine(DataRoot, "com.readm.host.json"); } }
        public static string ShellExe { get { return Path.Combine(ShellDir, "ReaDM.Shell.exe"); } }
        public static string HostExe { get { return Path.Combine(HostDir, "ReaDM.Host.exe"); } }
        public static string InstallerExe { get { return Path.Combine(InstallRoot, "ReaDM.Installer.exe"); } }
        public static string StartMenuDir { get { return Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.StartMenu), "Programs", "ReaDM"); } }
        public static string AppLnk { get { return Path.Combine(StartMenuDir, "ReaDM.lnk"); } }
        public static string DesktopLnk { get { return Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.DesktopDirectory), "ReaDM.lnk"); } }
        public static string UninstallLnk { get { return Path.Combine(StartMenuDir, "Uninstall ReaDM.lnk"); } }
        public static string RecoveryDoc { get { return Path.Combine(InstallRoot, "README-recovery.md"); } }
        public static string IdsFile { get { return Path.Combine(DataRoot, "extension-ids.json"); } }
        public const string RunKeyName = "Software\\Microsoft\\Windows\\CurrentVersion\\Run";
        public const string RunValueName = "ReaDM";
        public const string UninstallKeyName = "Software\\Microsoft\\Windows\\CurrentVersion\\Uninstall\\ReaDM";
        public const string NmHostId = "com.readm.host";
        public static string ChromeNmKey { get { return "Software\\Google\\Chrome\\NativeMessagingHosts\\" + NmHostId; } }
        public static string EdgeNmKey { get { return "Software\\Microsoft\\Edge\\NativeMessagingHosts\\" + NmHostId; } }
        public const string ChromeExeA = "C:\\Program Files\\Google\\Chrome\\Application\\chrome.exe";
        public const string ChromeExeB = "C:\\Program Files (x86)\\Google\\Chrome\\Application\\chrome.exe";
        public const string EdgeExeA = "C:\\Program Files (x86)\\Microsoft\\Edge\\Application\\msedge.exe";
        public const string EdgeExeB = "C:\\Program Files\\Microsoft\\Edge\\Application\\msedge.exe";
        public const string VersionText = "0.1.0";

        static readonly JsonSerializerOptions JsonOpts = new JsonSerializerOptions { WriteIndented = true };

        class IdsConfig
        {
            [JsonPropertyName("allowed_origins")] public List<string> AllowedOrigins { get; set; }
        }

        class HostManifest
        {
            [JsonPropertyName("name")] public string Name { get; set; }
            [JsonPropertyName("description")] public string Description { get; set; }
            [JsonPropertyName("path")] public string Path { get; set; }
            [JsonPropertyName("type")] public string Type { get; set; }
            [JsonPropertyName("allowed_origins")] public List<string> AllowedOrigins { get; set; }
        }

        public static bool ChromeDetected()
        {
            return File.Exists(ChromeExeA) || File.Exists(ChromeExeB);
        }

        public static bool EdgeDetected()
        {
            return File.Exists(EdgeExeA) || File.Exists(EdgeExeB);
        }

        public static List<string> GetExtensionIds(List<string> log)
        {
            if (File.Exists(IdsFile))
            {
                try
                {
                    var cfg = JsonSerializer.Deserialize<IdsConfig>(File.ReadAllText(IdsFile));
                    if (cfg != null && cfg.AllowedOrigins != null && cfg.AllowedOrigins.Count > 0)
                    {
                        log.Add("extension ids: from " + IdsFile);
                        return cfg.AllowedOrigins;
                    }
                }
                catch { }
            }
            var defs = new List<string> { "chrome-extension://" + DefaultExtensionId() + "/" };
            try
            {
                Directory.CreateDirectory(DataRoot);
                File.WriteAllText(IdsFile, JsonSerializer.Serialize(new IdsConfig { AllowedOrigins = defs }, JsonOpts));
                log.Add("extension ids: default written to " + IdsFile);
            }
            catch { }
            return defs;
        }

        public static string DefaultExtensionId()
        {
            return "haeddpbbkachpmpefgcpcpifedljcicm";
        }

        public static string ExtractEmbeddedPayload(List<string> log)
        {
            var asm = typeof(InstallerOps).Assembly;
            using (var rs = asm.GetManifestResourceStream("ReaDM.Installer.payload.zip"))
            {
                if (rs == null)
                {
                    log.Add("no embedded payload (dev build - run packaging\\build-installer.ps1)");
                    return null;
                }
                string root = Path.Combine(Path.GetTempPath(), "readm-payload-" + Guid.NewGuid().ToString("N").Substring(0, 8));
                ZipFile.ExtractToDirectory(rs, root);
                log.Add("embedded payload extracted to " + root);
                return root;
            }
        }

        public static void Install(string appLayoutDir, string hostLayoutDir, List<string> log)
        {
            if (string.IsNullOrEmpty(appLayoutDir) || !File.Exists(Path.Combine(appLayoutDir, "ReaDM.Shell.exe")))
                throw new ArgumentException("--app-layout must point to a Shell build output dir");
            if (string.IsNullOrEmpty(hostLayoutDir) || !File.Exists(Path.Combine(hostLayoutDir, "ReaDM.Host.exe")))
                throw new ArgumentException("--host-layout must point to a Host build output dir");
            log.Add("stopping running app for file refresh");
            StopProcesses("ReaDM.Shell");
            StopProcesses("ReaDM.Host");
            System.Threading.Thread.Sleep(400);
            log.Add("1 deploy files");
            if (Directory.Exists(InstallRoot)) Directory.Delete(InstallRoot, true);
            CopyTree(appLayoutDir, ShellDir);
            CopyTree(hostLayoutDir, HostDir);
            Directory.CreateDirectory(InstallRoot);
            SelfCopy(log);
            log.Add("2 native messaging host manifest");
            var ids = GetExtensionIds(log);
            var mf = new HostManifest
            {
                Name = NmHostId,
                Description = "ReaDM native messaging host",
                Path = HostExe,
                Type = "stdio",
                AllowedOrigins = ids
            };
            Directory.CreateDirectory(DataRoot);
            File.WriteAllText(ManifestPath, JsonSerializer.Serialize(mf, JsonOpts));
            log.Add("3 browser registration");
            bool chrome = ChromeDetected();
            bool edge = EdgeDetected();
            if (chrome) SetNmKey(ChromeNmKey); else log.Add("Chrome: not detected, skipping");
            if (edge) SetNmKey(EdgeNmKey); else log.Add("Edge: not detected, skipping");
            log.Add("4 shortcuts + autostart");
            Directory.CreateDirectory(StartMenuDir);
            Shortcut.Create(ShellExe, ShellDir, "ReaDM download manager", AppLnk, ShellExe);
            Shortcut.Create(ShellExe, ShellDir, "ReaDM download manager", DesktopLnk, ShellExe);
            Shortcut.Create(InstallerExe, InstallRoot, "Uninstall ReaDM", UninstallLnk, InstallerExe);
            SetRunValue();
            log.Add("5 apps list entry + recovery guide");
            SetUninstallEntry();
            File.WriteAllText(RecoveryDoc, RecoveryText());
            log.Add("install layout " + appLayoutDir + " + " + hostLayoutDir);
        }

        public static void Uninstall(bool synchronousDirDelete, List<string> log)
        {
            log.Add("stopping app components");
            StopProcesses("ReaDM.Shell");
            StopProcesses("ReaDM.Host");
            log.Add("1 startup + shortcuts");
            ClearRunValue();
            if (Directory.Exists(StartMenuDir)) Directory.Delete(StartMenuDir, true);
            TryFileDelete(DesktopLnk);
            log.Add("2 browser registration (both browsers, ours only)");
            DeleteKeyTree(ChromeNmKey);
            DeleteKeyTree(EdgeNmKey);
            log.Add("3 manifest + install dir");
            TryFileDelete(ManifestPath);
            TryFileDelete(IdsFile);
            TryFileDelete(Path.Combine(DataRoot, "com.readm.host.json"));
            bool selfRunFromRoot = RunningFromInstallRoot();
            if (synchronousDirDelete && !selfRunFromRoot)
            {
                if (Directory.Exists(InstallRoot)) Directory.Delete(InstallRoot, true);
            }
            else
            {
                var psi = new ProcessStartInfo("cmd.exe", "/c ping -n 3 127.0.0.1 > nul & rd /s /q \"" + InstallRoot + "\"")
                {
                    UseShellExecute = false,
                    CreateNoWindow = true
                };
                Process.Start(psi);
            }
            log.Add("4 apps list entry");
            DeleteKeyTree(UninstallKeyName);
        }

        public static void VerifyInstall(List<string> log)
        {
            Check(log, File.Exists(ShellExe), "app exe deployed");
            Check(log, File.Exists(HostExe), "host exe deployed");
            Check(log, File.Exists(ManifestPath), "NM manifest exists");
            if (File.Exists(ManifestPath))
            {
                try
                {
                    var mf = JsonSerializer.Deserialize<HostManifest>(File.ReadAllText(ManifestPath));
                    Check(log, mf != null && mf.Name == NmHostId, "manifest name");
                    Check(log, mf != null && mf.Path == HostExe, "manifest host path");
                    Check(log, mf != null && mf.AllowedOrigins != null && mf.AllowedOrigins.Contains("chrome-extension://" + DefaultExtensionId() + "/"), "manifest allowed_origins");
                }
                catch (Exception ex) { log.Add("FAIL manifest parse: " + ex.Message); }
            }
            if (ChromeDetected()) Check(log, KeyDefaultEquals(ChromeNmKey, ManifestPath), "Chrome NM key registered (detected)");
            else log.Add("PASS-SKIP Chrome not detected (skip)");
            if (EdgeDetected()) Check(log, KeyDefaultEquals(EdgeNmKey, ManifestPath), "Edge NM key registered (detected)");
            else log.Add("PASS-SKIP Edge not detected (skip)");
            Check(log, File.Exists(AppLnk), "start menu app shortcut");
            Check(log, File.Exists(UninstallLnk), "start menu uninstall shortcut");
            Check(log, RunValueEquals(ShellExe), "autostart run value");
            var uns = Registry.CurrentUser.OpenSubKey(UninstallKeyName);
            bool unOk = false;
            string us = null;
            if (uns != null)
            {
                us = Convert.ToString(uns.GetValue("UninstallString"));
                unOk = !string.IsNullOrEmpty(us) && us.Contains("--uninstall");
            }
            Check(log, unOk, "uninstall entry present");
            Check(log, File.Exists(RecoveryDoc), "recovery guide shipped");
        }

        public static void VerifyUninstall(List<string> log)
        {
            Check(log, !File.Exists(ManifestPath), "NM manifest removed");
            Check(log, !KeyExists(ChromeNmKey), "Chrome NM key removed");
            Check(log, !KeyExists(EdgeNmKey), "Edge NM key removed");
            Check(log, !Directory.Exists(StartMenuDir), "start menu folder removed");
            Check(log, !RunValueExists(), "autostart value removed");
            Check(log, !KeyExists(UninstallKeyName), "apps list entry removed");
            Check(log, !Directory.Exists(InstallRoot), "install dir removed");
            Check(log, Directory.Exists(DataRoot), "user data kept (downloads/journal)");
        }

        static void Check(List<string> log, bool pass, string what)
        {
            log.Add((pass ? "PASS " : "FAIL ") + what);
        }

        static void StopProcesses(string name)
        {
            foreach (var p in Process.GetProcessesByName(name))
            {
                try { p.Kill(); } catch { }
            }
        }

        static void CopyTree(string src, string dst)
        {
            Directory.CreateDirectory(dst);
            foreach (var f in Directory.GetFiles(src))
                File.Copy(f, Path.Combine(dst, Path.GetFileName(f)), true);
            foreach (var d in Directory.GetDirectories(src))
                CopyTree(d, Path.Combine(dst, Path.GetFileName(d)));
        }

        static void SelfCopy(List<string> log)
        {
            var src = Environment.ProcessPath;
            if (string.IsNullOrEmpty(src)) return;
            if (string.Equals(src, InstallerExe, StringComparison.OrdinalIgnoreCase))
            {
                log.Add("installer already in install root");
                return;
            }
            File.Copy(src, InstallerExe, true);
        }

        static void SetNmKey(string key)
        {
            using (var k = Registry.CurrentUser.CreateSubKey(key))
            {
                k.SetValue(null, ManifestPath);
            }
        }

        static bool KeyDefaultEquals(string key, string expected)
        {
            using (var k = Registry.CurrentUser.OpenSubKey(key))
            {
                if (k == null) return false;
                return Convert.ToString(k.GetValue(null)) == expected;
            }
        }

        static bool KeyExists(string key)
        {
            return Registry.CurrentUser.OpenSubKey(key) != null;
        }

        static void DeleteKeyTree(string key)
        {
            try { Registry.CurrentUser.DeleteSubKeyTree(key, false); } catch { }
        }

        static void SetRunValue()
        {
            using (var k = Registry.CurrentUser.CreateSubKey(RunKeyName))
            {
                k.SetValue(RunValueName, "\"" + ShellExe + "\"");
            }
        }

        static void ClearRunValue()
        {
            using (var k = Registry.CurrentUser.OpenSubKey(RunKeyName, true))
            {
                if (k != null) k.DeleteValue(RunValueName, false);
            }
        }

        static bool RunValueEquals(string expected)
        {
            using (var k = Registry.CurrentUser.OpenSubKey(RunKeyName))
            {
                if (k == null) return false;
                return Convert.ToString(k.GetValue(RunValueName)) == "\"" + expected + "\"";
            }
        }

        static bool RunValueExists()
        {
            using (var k = Registry.CurrentUser.OpenSubKey(RunKeyName))
            {
                return k != null && k.GetValue(RunValueName) != null;
            }
        }

        static void SetUninstallEntry()
        {
            using (var k = Registry.CurrentUser.CreateSubKey(UninstallKeyName))
            {
                k.SetValue("DisplayName", "ReaDM");
                k.SetValue("DisplayVersion", VersionText);
                k.SetValue("Publisher", "ReaDM");
                k.SetValue("InstallLocation", InstallRoot);
                k.SetValue("DisplayIcon", ShellExe);
                k.SetValue("UninstallString", "\"" + InstallerExe + "\" --uninstall");
                k.SetValue("NoModify", 1);
                k.SetValue("NoRepair", 1);
            }
        }

        static void TryFileDelete(string path)
        {
            try { if (File.Exists(path)) File.Delete(path); } catch { }
        }

        static bool RunningFromInstallRoot()
        {
            var exe = Environment.ProcessPath;
            if (string.IsNullOrEmpty(exe)) return false;
            return exe.StartsWith(InstallRoot, StringComparison.OrdinalIgnoreCase);
        }

        static string RecoveryText()
        {
            var b = new System.Text.StringBuilder();
            b.AppendLine("# ReaDM integration recovery guide");
            b.AppendLine();
            b.AppendLine("Installed files (per-user, no admin):");
            b.AppendLine("- app: `" + ShellExe + "` (main app, capture pipe `ReaDM.Capture`, config `%LOCALAPPDATA%\\ReaDM`)");
            b.AppendLine("- host: `" + HostExe + "` (browser native-messaging peer, registered as `" + NmHostId + "`)");
            b.AppendLine("- browser manifest: `" + ManifestPath + "` - HKCU keys point here:");
            b.AppendLine("  - `Software\\Google\\Chrome\\NativeMessagingHosts\\" + NmHostId + "`");
            b.AppendLine("  - `Software\\Microsoft\\Edge\\NativeMessagingHosts\\" + NmHostId + "`");
            b.AppendLine("- extension ids: `" + IdsFile + "` (add `chrome-extension://<STORE_ID>/` entries without rebuilding)");
            b.AppendLine();
            b.AppendLine("If clicking the browser action does nothing:");
            b.AppendLine("1. Start ReaDM once (the capture listener runs inside the app).");
            b.AppendLine("2. Check the registry default value above points at this manifest, and the manifest `path` at the host exe.");
            b.AppendLine("3. Reinstall repairs all of the above in one pass (upgrade-style overwrite).");
            b.AppendLine();
            b.AppendLine("Uninstall: Start Menu > ReaDM > Uninstall ReaDM (or Windows Settings > Apps > ReaDM).");
            b.AppendLine("Your downloads/journal/settings under `%LOCALAPPDATA%\\ReaDM` are kept.");
            return b.ToString();
        }
    }
}
