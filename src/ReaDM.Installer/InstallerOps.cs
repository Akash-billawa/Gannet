using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.IO.Compression;
using System.Reflection;
using System.Text.Json;
using System.Text.Json.Serialization;
using Microsoft.Win32;
using System.Security.Cryptography;
using System.Runtime.CompilerServices;
using ReaDM.Core.Updates;

[assembly: InternalsVisibleTo("ReaDM.Installer.Tests")]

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
        public static string StartMenuDir { get { return Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.StartMenu), "Programs", "Gannet"); } }
        public static string LegacyStartMenuDir { get { return Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.StartMenu), "Programs", "ReaDM"); } }
        public static string AppLnk { get { return Path.Combine(StartMenuDir, "Gannet.lnk"); } }
        public static string DesktopLnk { get { return Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.DesktopDirectory), "Gannet.lnk"); } }
        public static string LegacyDesktopLnk { get { return Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.DesktopDirectory), "ReaDM.lnk"); } }
        public static string UninstallLnk { get { return Path.Combine(StartMenuDir, "Uninstall Gannet.lnk"); } }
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

        // TASK 0.39 (AT-01): non-breaking sandbox surface for the installer.
        // null/absent == production behaviour, byte-for-byte identical to the
        // historic single-argument flow (existing callers unchanged).
        // Disposable verification passes InstallRoot/DataRoot inside a safe
        // directory plus SkipProcessKill = true and SkipShellIntegration =
        // true, which runs the file-layout + Native Messaging manifest
        // generation logic for real but NEVER kills a process and NEVER
        // touches HKCU (Run key / NativeMessagingHosts), the Start Menu,
        // the Desktop, or the uninstall entry.
        public sealed record InstallOptions(
            string InstallRoot = null,
            string DataRoot = null,
            bool SkipProcessKill = false,
            bool SkipShellIntegration = false,
            IReadOnlyList<string> ExtensionIds = null);

        public static void Install(string appLayoutDir, string hostLayoutDir, List<string> log)
            => Install(appLayoutDir, hostLayoutDir, log, null);

        /// <summary>
        /// WP-M5 entry point used by the WPF UI: runs the §5.8 transactional engine
        /// with the extracted payload hashed before any binary is touched.
        /// </summary>
        public static InstallTransactionResult InstallTransactional(string appLayoutDir, string hostLayoutDir,
            List<string> log)
        {
            var payloadRoot = Directory.GetParent(Path.GetFullPath(appLayoutDir))!.FullName;
            var hashes = new Dictionary<string, string>();
            foreach (var file in Directory.GetFiles(payloadRoot, "*", SearchOption.AllDirectories))
            {
                var relative = Path.GetRelativePath(payloadRoot, file).Replace('\\', '/');
                hashes[relative] = Convert.ToHexString(SHA256.HashData(File.ReadAllBytes(file)));
            }
            var installed = SemanticVersion.TryParse(VersionText, out var parsed)
                ? parsed : new SemanticVersion(0, 1, 0);
            var target = new SemanticVersion(0, 5, 11);
            var engine = new TransactionalInstallerEngine(
                new WindowsRunningAppCoordinator(),
                new WindowsInstallerSystemIntegrator());
            var result = engine.InstallAsync(new InstallTransactionConfig(
                InstallRoot, DataRoot, payloadRoot, installed, target, hashes,
                RequireAuthenticode: false)).GetAwaiter().GetResult();
            log.Add(result.Succeeded ? "TRANSACTION-COMMIT" : "TRANSACTION-" + result.ErrorCode + ": " + result.Reason);
            return result;
        }

        public static void Install(string appLayoutDir, string hostLayoutDir, List<string> log, InstallOptions options)
        {
            if (string.IsNullOrEmpty(appLayoutDir) || !File.Exists(Path.Combine(appLayoutDir, "ReaDM.Shell.exe")))
                throw new ArgumentException("--app-layout must point to a Shell build output dir");
            if (string.IsNullOrEmpty(hostLayoutDir) || !File.Exists(Path.Combine(hostLayoutDir, "ReaDM.Host.exe")))
                throw new ArgumentException("--host-layout must point to a Host build output dir");
            var installRoot = options?.InstallRoot ?? InstallRoot;
            var dataRoot = options?.DataRoot ?? DataRoot;
            var shellDir = Path.Combine(installRoot, "app");
            var hostDir = Path.Combine(installRoot, "host");
            var shellExe = Path.Combine(shellDir, "ReaDM.Shell.exe");
            var hostExe = Path.Combine(hostDir, "ReaDM.Host.exe");
            var startMenuDir = options?.InstallRoot is null ? StartMenuDir : Path.Combine(installRoot, "StartMenu");
            var desktopDir = options?.InstallRoot is null ? Environment.GetFolderPath(Environment.SpecialFolder.DesktopDirectory) : Path.Combine(installRoot, "Desktop");
            var appLnk = Path.Combine(startMenuDir, "Gannet.lnk");
            var uninstallLnk = Path.Combine(startMenuDir, "Uninstall Gannet.lnk");
            var desktopLnk = Path.Combine(desktopDir, "Gannet.lnk");
            var manifestPath = Path.Combine(dataRoot, "com.readm.host.json");
            var recoveryDoc = Path.Combine(installRoot, "README-recovery.md");
            bool sandbox = options?.InstallRoot is not null || options?.DataRoot is not null;
            bool skipKill = options?.SkipProcessKill == true;
            bool skipIntegration = options?.SkipShellIntegration == true;

            if (skipKill)
            {
                log.Add("process-kill skipped (sandbox); no processes stopped");
            }
            else
            {
                log.Add("stopping running app for file refresh");
                StopProcesses("ReaDM.Shell");
                StopProcesses("ReaDM.Host");
                System.Threading.Thread.Sleep(400);
            }

            log.Add("1 deploy files");
            Directory.CreateDirectory(installRoot);
            // Manifest first (no writes), then sweep what the payload does not
            // carry, then sync file by file. A file held open by a running
            // engine (e.g. app\\aria2c.exe) is skipped when the bytes are
            // identical to the payload (SHA-256 match) or renamed to a pending
            // .old.<ticks> stray and swapped when they differ. Sweeping before
            // the deploy keeps .old.<ticks> strays produced by THIS run for a
            // later install to collect.
            var appManifest = ComputeManifest(appLayoutDir);
            var hostManifest = ComputeManifest(hostLayoutDir);
            SweepStaleFiles(installRoot, appManifest, hostManifest, log);
            DeployTree(appLayoutDir, shellDir, "app", log);
            DeployTree(hostLayoutDir, hostDir, "host", log);
            Directory.CreateDirectory(installRoot);
            if (sandbox)
            {
                // SelfCopy writes the installer's own exe into the install
                // root (used for uninstall). Sandbox: skip it; the layout
                // under verification is the app+host pair only.
                log.Add("self-copy skipped (sandbox)");
            }
            else
            {
                SelfCopy(log);
            }

            log.Add("2 native messaging host manifest");
            var ids = options?.ExtensionIds ?? (sandbox
                ? new List<string> { "chrome-extension://" + DefaultExtensionId() + "/" }
                : GetExtensionIds(log));
            var mf = new HostManifest
            {
                Name = NmHostId,
                Description = "ReaDM native messaging host",
                Path = hostExe,
                Type = "stdio",
                AllowedOrigins = mfAllowedOrigins(ids)
            };
            Directory.CreateDirectory(dataRoot);
            File.WriteAllText(manifestPath, JsonSerializer.Serialize(mf, JsonOpts));

            if (skipIntegration)
            {
                log.Add("shell integration skipped (sandbox): no registry writes, no shortcuts, no Run value, no uninstall entry");
            }
            else
            {
                log.Add("3 browser registration");
                bool chrome = ChromeDetected();
                bool edge = EdgeDetected();
                if (chrome) SetNmKey(ChromeNmKey); else log.Add("Chrome: not detected, skipping");
                if (edge) SetNmKey(EdgeNmKey); else log.Add("Edge: not detected, skipping");
                log.Add("4 shortcuts + autostart");
                TryFileDelete(LegacyDesktopLnk);
                try { if (Directory.Exists(LegacyStartMenuDir)) Directory.Delete(LegacyStartMenuDir, true); } catch { }
                Directory.CreateDirectory(startMenuDir);
                Shortcut.Create(shellExe, shellDir, "Gannet — Dives fast. Brings it back.", appLnk, shellExe);
                Shortcut.Create(shellExe, shellDir, "Gannet — Dives fast. Brings it back.", desktopLnk, shellExe);
                Shortcut.Create(Path.Combine(installRoot, "ReaDM.Installer.exe"), installRoot, "Uninstall Gannet", uninstallLnk, Path.Combine(installRoot, "ReaDM.Installer.exe"));
                SetRunValue();
                log.Add("5 apps list entry + recovery guide");
                SetUninstallEntry();
            }
            File.WriteAllText(recoveryDoc, RecoveryText());
            log.Add("install layout " + appLayoutDir + " + " + hostLayoutDir);
        }

        private static List<string> mfAllowedOrigins(IReadOnlyList<string> ids)
        {
            var list = new List<string>();
            foreach (var raw in ids)
            {
                if (string.IsNullOrWhiteSpace(raw)) continue;
                // Accept legacy bare ids and fully-formed origins.
                list.Add(raw.StartsWith("chrome-extension://", StringComparison.OrdinalIgnoreCase)
                    ? (raw.EndsWith("/", StringComparison.Ordinal) ? raw : raw + "/")
                    : "chrome-extension://" + raw.Trim() + "/");
            }
            if (list.Count == 0) list.Add("chrome-extension://" + DefaultExtensionId() + "/");
            return list;
        }

        public static void Uninstall(bool synchronousDirDelete, List<string> log)
        {
            log.Add("stopping app components");
            StopProcesses("ReaDM.Shell");
            StopProcesses("ReaDM.Host");
            log.Add("1 startup + shortcuts");
            ClearRunValue();
            if (Directory.Exists(StartMenuDir)) Directory.Delete(StartMenuDir, true);
            if (Directory.Exists(LegacyStartMenuDir)) Directory.Delete(LegacyStartMenuDir, true);
            TryFileDelete(DesktopLnk);
            TryFileDelete(LegacyDesktopLnk);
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
            => VerifyInstall(log, null);

        public static void VerifyInstall(List<string> log, InstallOptions options)
        {
            var installRoot = options?.InstallRoot ?? InstallRoot;
            var dataRoot = options?.DataRoot ?? DataRoot;
            var shellExe = Path.Combine(installRoot, "app", "ReaDM.Shell.exe");
            var hostExe = Path.Combine(installRoot, "host", "ReaDM.Host.exe");
            var startMenuDir = options?.InstallRoot is null ? StartMenuDir : Path.Combine(installRoot, "StartMenu");
            var appLnk = Path.Combine(startMenuDir, "Gannet.lnk");
            var uninstallLnk = Path.Combine(startMenuDir, "Uninstall Gannet.lnk");
            var manifestPath = Path.Combine(dataRoot, "com.readm.host.json");
            var recoveryDoc = Path.Combine(installRoot, "README-recovery.md");
            bool skipIntegration = options?.SkipShellIntegration == true;

            Check(log, File.Exists(shellExe), "app exe deployed");
            Check(log, File.Exists(hostExe), "host exe deployed");
            Check(log, File.Exists(manifestPath), "NM manifest exists");
            if (File.Exists(manifestPath))
            {
                try
                {
                    var mf = JsonSerializer.Deserialize<HostManifest>(File.ReadAllText(manifestPath));
                    Check(log, mf != null && mf.Name == NmHostId, "manifest name");
                    Check(log, mf != null && mf.Path == hostExe, "manifest host path");
                    Check(log, mf != null && mf.AllowedOrigins != null && mf.AllowedOrigins.Contains("chrome-extension://" + DefaultExtensionId() + "/"), "manifest allowed_origins");
                }
                catch (Exception ex) { log.Add("FAIL manifest parse: " + ex.Message); }
            }
            if (skipIntegration)
            {
                log.Add("PASS-SKIP Chrome NM key (sandbox - registry untouched)");
                log.Add("PASS-SKIP Edge NM key (sandbox - registry untouched)");
                log.Add("PASS-SKIP start menu shortcuts (sandbox - shell untouched)");
                log.Add("PASS-SKIP Run value (sandbox - registry untouched)");
                log.Add("PASS-SKIP uninstall entry (sandbox - registry untouched)");
            }
            else
            {
                if (ChromeDetected()) Check(log, KeyDefaultEquals(ChromeNmKey, manifestPath), "Chrome NM key registered (detected)");
                else log.Add("PASS-SKIP Chrome not detected (skip)");
                if (EdgeDetected()) Check(log, KeyDefaultEquals(EdgeNmKey, manifestPath), "Edge NM key registered (detected)");
                else log.Add("PASS-SKIP Edge not detected (skip)");
                Check(log, File.Exists(appLnk), "start menu app shortcut");
                Check(log, File.Exists(uninstallLnk), "start menu uninstall shortcut");
                Check(log, RunValueEquals(shellExe), "autostart run value");
                var uns = Registry.CurrentUser.OpenSubKey(UninstallKeyName);
                bool unOk = false;
                string us = null;
                if (uns != null)
                {
                    us = Convert.ToString(uns.GetValue("UninstallString"));
                    unOk = !string.IsNullOrEmpty(us) && us.Contains("--uninstall");
                }
                Check(log, unOk, "uninstall entry present");
            }
            Check(log, File.Exists(recoveryDoc), "recovery guide shipped");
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

        // Computes the dst-relative payload set ('/'-separated) without writing.
        static HashSet<string> ComputeManifest(string srcRoot)
        {
            var manifest = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            foreach (var file in Directory.GetFiles(srcRoot, "*", SearchOption.AllDirectories))
            {
                manifest.Add(Path.GetRelativePath(srcRoot, file).Replace('\\', '/'));
            }
            return manifest;
        }

        // Syncs the payload tree file by file (CopyTree replacement).
        static void DeployTree(string src, string dst, string prefix, List<string> log)
        {
            DeployInto(src, src, dst, prefix, log);
        }

        static void DeployInto(string srcCurrent, string srcRoot, string dstRoot, string prefix,
            List<string> log)
        {
            var dstCurrent = srcCurrent == srcRoot
                ? dstRoot
                : Path.Combine(dstRoot, Path.GetRelativePath(srcRoot, srcCurrent));
            Directory.CreateDirectory(dstCurrent);
            foreach (var file in Directory.GetFiles(srcCurrent))
            {
                var rel = Path.GetRelativePath(srcRoot, file).Replace('\\', '/');
                DeployFile(file, Path.Combine(dstCurrent, Path.GetFileName(file)),
                    prefix + "/" + rel, log);
            }
            foreach (var dir in Directory.GetDirectories(srcCurrent))
            {
                DeployInto(dir, srcRoot, dstRoot, prefix, log);
            }
        }

        static void DeployFile(string src, string dst, string logRel, List<string> log)
        {
            try
            {
                File.Copy(src, dst, true);
                return;
            }
            catch (Exception ex) when (ex is IOException || ex is UnauthorizedAccessException)
            {
                // The destination is locked (running engine / mapped image).
                // Identical bytes: skip and keep going; the payload is already
                // on disk byte for byte.
                var srcHash = Sha256(src, shareAll: false);
                var dstHash = Sha256(dst, shareAll: true);
                if (srcHash != null && dstHash != null
                    && string.Equals(srcHash, dstHash, StringComparison.OrdinalIgnoreCase))
                {
                    log.Add("Skipped locked identical file: " + logRel + " (SHA-256 match)");
                    return;
                }
                // Different bytes: a mapped image can be renamed even though it
                // cannot be overwritten in place; the new payload file lands at
                // the canonical path and the .old.<ticks> stray is swept on a
                // later install (or kept, locked, on this one).
                try
                {
                    var old = dst + ".old." + DateTime.UtcNow.Ticks;
                    File.Move(dst, old);
                    log.Add("Renamed locked file to pending: " + logRel + ".old.<ticks>");
                    File.Copy(src, dst, true);
                    log.Add("Swapped in new file: " + logRel);
                }
                catch (Exception moveEx) when (moveEx is IOException
                    || moveEx is UnauthorizedAccessException)
                {
                    throw new InvalidOperationException(
                        "Installer cannot replace locked file " + logRel
                        + " (" + moveEx.Message + "). Close the program holding it and run the installer again.",
                        moveEx);
                }
            }
        }

        static string Sha256(string path, bool shareAll)
        {
            try
            {
                using var stream = shareAll
                    ? new FileStream(path, FileMode.Open, FileAccess.Read,
                        FileShare.ReadWrite | FileShare.Delete)
                    : File.OpenRead(path);
                using var sha = SHA256.Create();
                return Convert.ToHexString(sha.ComputeHash(stream));
            }
            catch
            {
                return null;
            }
        }

        // Removes files under the install root that the fresh payload does not
        // carry. Locked strays (e.g. a just-renamed .old.<ticks>) are kept and
        // logged; the sweep never fails the install.
        static void SweepStaleFiles(string installRoot,
            HashSet<string> appManifest, HashSet<string> hostManifest, List<string> log)
        {
            foreach (var file in Directory.EnumerateFiles(installRoot, "*", SearchOption.AllDirectories))
            {
                var rel = Path.GetRelativePath(installRoot, file).Replace('\\', '/');
                var fromApp = rel.StartsWith("app/", StringComparison.OrdinalIgnoreCase);
                var fromHost = rel.StartsWith("host/", StringComparison.OrdinalIgnoreCase);
                if (fromApp && appManifest.Contains(rel.Substring(4))) continue;
                if (fromHost && hostManifest.Contains(rel.Substring(5))) continue;
                if (!fromApp && !fromHost
                    && (string.Equals(rel, "ReaDM.Installer.exe", StringComparison.OrdinalIgnoreCase)
                        || string.Equals(rel, "README-recovery.md", StringComparison.OrdinalIgnoreCase)))
                    continue;
                try
                {
                    File.Delete(file);
                    log.Add("Removed stale file: " + rel);
                }
                catch (Exception ex) when (ex is IOException || ex is UnauthorizedAccessException)
                {
                    log.Add("Kept (locked): " + rel);
                }
            }
            // Best effort: drop directories left empty by the sweep.
            foreach (var dir in Directory.EnumerateDirectories(installRoot, "*", SearchOption.AllDirectories)
                .OrderByDescending(d => d.Length))
            {
                try
                {
                    if (!Directory.EnumerateFileSystemEntries(dir).Any()) Directory.Delete(dir);
                }
                catch (Exception ex) when (ex is IOException || ex is UnauthorizedAccessException)
                {
                }
            }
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
                k.SetValue("DisplayName", "Gannet");
                k.SetValue("DisplayVersion", VersionText);
                k.SetValue("Publisher", "Gannet");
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
            b.AppendLine("# Gannet integration recovery guide");
            b.AppendLine();
            b.AppendLine("Installed files (per-user, no admin):");
            b.AppendLine("- app: `" + ShellExe + "` (main app, capture pipe `ReaDM.Capture.<UserSID>`, config `%LOCALAPPDATA%\\ReaDM`)");
            b.AppendLine("- host: `" + HostExe + "` (browser native-messaging peer, registered as `" + NmHostId + "`)");
            b.AppendLine("- browser manifest: `" + ManifestPath + "` - HKCU keys point here:");
            b.AppendLine("  - `Software\\Google\\Chrome\\NativeMessagingHosts\\" + NmHostId + "`");
            b.AppendLine("  - `Software\\Microsoft\\Edge\\NativeMessagingHosts\\" + NmHostId + "`");
            b.AppendLine("- extension ids: `" + IdsFile + "` (add `chrome-extension://<STORE_ID>/` entries without rebuilding)");
            b.AppendLine();
            b.AppendLine("If clicking the browser action does nothing:");
            b.AppendLine("1. Start Gannet once (the capture listener runs inside the app).");
            b.AppendLine("2. Check the registry default value above points at this manifest, and the manifest `path` at the host exe.");
            b.AppendLine("3. Reinstall repairs all of the above in one pass (upgrade-style overwrite).");
            b.AppendLine();
            b.AppendLine("Uninstall: Start Menu > Gannet > Uninstall Gannet (or Windows Settings > Apps > Gannet).");
            b.AppendLine("Your downloads/journal/settings under `%LOCALAPPDATA%\\ReaDM` are kept.");
            return b.ToString();
        }
    }
}

