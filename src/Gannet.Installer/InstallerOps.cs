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
using Gannet.Core.Networking;
using Gannet.Core.Updates;

[assembly: InternalsVisibleTo("Gannet.Installer.Tests")]

namespace Gannet.Installer
{
    internal static class InstallerOps
    {
        public static string InstallRoot { get { return Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "Programs", "Gannet"); } }
        public static string ShellDir { get { return Path.Combine(InstallRoot, "app"); } }
        public static string HostDir { get { return Path.Combine(InstallRoot, "host"); } }
        public static string ConnectorDir { get { return Path.Combine(InstallRoot, "connector"); } }
        public static string DataRoot { get { return Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "Gannet"); } }
        public static string ManifestPath { get { return Path.Combine(DataRoot, "com.gannet.host.json"); } }
        public static string ShellExe { get { return Path.Combine(ShellDir, "Gannet.Shell.exe"); } }
        public static string HostExe { get { return Path.Combine(HostDir, "Gannet.Host.exe"); } }
        public static string InstallerExe { get { return Path.Combine(InstallRoot, "Gannet.Installer.exe"); } }
        public static string StartMenuDir { get { return Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.StartMenu), "Programs", "Gannet"); } }
        public static string LegacyStartMenuDir { get { return Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.StartMenu), "Programs", "Gannet"); } }
        public static string AppLnk { get { return Path.Combine(StartMenuDir, "Gannet.lnk"); } }
        public static string DesktopLnk { get { return Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.DesktopDirectory), "Gannet.lnk"); } }
        public static string LegacyDesktopLnk { get { return Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.DesktopDirectory), "Gannet.lnk"); } }
        public static string UninstallLnk { get { return Path.Combine(StartMenuDir, "Uninstall Gannet.lnk"); } }
        public static string RecoveryDoc { get { return Path.Combine(InstallRoot, "README-recovery.md"); } }
        public static string IdsFile { get { return Path.Combine(DataRoot, "extension-ids.json"); } }
        public const string RunKeyName = "Software\\Microsoft\\Windows\\CurrentVersion\\Run";
        public const string RunValueName = "Gannet";
        public const string UninstallKeyName = "Software\\Microsoft\\Windows\\CurrentVersion\\Uninstall\\Gannet";
        public const string NmHostId = "com.gannet.host";
        public static string ChromeNmKey { get { return "Software\\Google\\Chrome\\NativeMessagingHosts\\" + NmHostId; } }
        public static string EdgeNmKey { get { return "Software\\Microsoft\\Edge\\NativeMessagingHosts\\" + NmHostId; } }
        public const string ChromeExeA = "C:\\Program Files\\Google\\Chrome\\Application\\chrome.exe";
        public const string ChromeExeB = "C:\\Program Files (x86)\\Google\\Chrome\\Application\\chrome.exe";
        public const string EdgeExeA = "C:\\Program Files (x86)\\Microsoft\\Edge\\Application\\msedge.exe";
        public const string EdgeExeB = "C:\\Program Files\\Microsoft\\Edge\\Application\\msedge.exe";
        public const string VersionText = "1.0.1";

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

        public static string DefaultExtensionId()
        {
            return NativeMessagingHost.DefaultChromiumExtensionId;
        }

        internal static string BuildChromiumManifestJson(string hostExe, string idsFileText)
            => NativeMessagingHost.Load(hostExe, idsFileText).ChromiumManifestJson();

        internal static NativeMessagingRegistrationResult RegisterBrowserHosts(
            string manifestPath,
            IEnumerable<string> detectedBrowserIds,
            INativeMessagingRegistry registry)
        {
            ArgumentNullException.ThrowIfNull(registry);
            var detected = new HashSet<string>(
                detectedBrowserIds ?? Array.Empty<string>(),
                StringComparer.OrdinalIgnoreCase);
            var targets = new List<NativeMessagingTarget>();
            if (detected.Contains("chrome"))
                targets.Add(new NativeMessagingTarget("chrome", "Google Chrome", ChromeNmKey, manifestPath, Installed: true, Enabled: true));
            if (detected.Contains("edge"))
                targets.Add(new NativeMessagingTarget("edge", "Microsoft Edge", EdgeNmKey, manifestPath, Installed: true, Enabled: true));
            return NativeMessagingRegistration.Apply(targets, registry);
        }

        internal static NativeMessagingRegistrationResult RemoveBrowserHosts(
            string manifestPath,
            INativeMessagingRegistry registry)
        {
            ArgumentNullException.ThrowIfNull(registry);
            var targets = new[]
            {
                new NativeMessagingTarget("chrome", "Google Chrome", ChromeNmKey, manifestPath, Installed: true, Enabled: false),
                new NativeMessagingTarget("edge", "Microsoft Edge", EdgeNmKey, manifestPath, Installed: true, Enabled: false)
            };
            return NativeMessagingRegistration.RemoveOwned(targets, registry);
        }

        public static string ExtractEmbeddedPayload(List<string> log)
        {
            var asm = typeof(InstallerOps).Assembly;
            using (var rs = asm.GetManifestResourceStream("Gannet.Installer.payload.zip"))
            {
                if (rs == null)
                {
                    log.Add("no embedded payload (dev build - run packaging\\build-installer.ps1)");
                    return null;
                }
                string root = Path.Combine(Path.GetTempPath(), "gannet-payload-" + Guid.NewGuid().ToString("N").Substring(0, 8));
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
            var target = SemanticVersion.TryParse(VersionText, out var parsedTarget)
                ? parsedTarget
                : new SemanticVersion(1, 0, 1);
            var engine = new TransactionalInstallerEngine(
                new WindowsRunningAppCoordinator(),
                new WindowsInstallerSystemIntegrator());
            var result = engine.InstallAsync(new InstallTransactionConfig(
                InstallRoot, DataRoot, payloadRoot, installed, target, hashes,
                RequireAuthenticode: false)).GetAwaiter().GetResult();
            if (result.Succeeded)
            {
                // Uninstall entry and Start Menu shortcut point here; a
                // framework-dependent installer needs its tiny native launcher.
                var installerLauncher = Path.Combine(payloadRoot, "installer", "Gannet.Installer.exe");
                if (File.Exists(installerLauncher))
                    File.Copy(installerLauncher, InstallerExe, true);
            }
            log.Add(result.Succeeded ? "TRANSACTION-COMMIT" : "TRANSACTION-" + result.ErrorCode + ": " + result.Reason);
            return result;
        }

        public static void Install(string appLayoutDir, string hostLayoutDir, List<string> log, InstallOptions options)
        {
            if (string.IsNullOrEmpty(appLayoutDir) || !File.Exists(Path.Combine(appLayoutDir, "Gannet.Shell.exe")))
                throw new ArgumentException("--app-layout must point to a Shell build output dir");
            if (string.IsNullOrEmpty(hostLayoutDir) || !File.Exists(Path.Combine(hostLayoutDir, "Gannet.Host.exe")))
                throw new ArgumentException("--host-layout must point to a Host build output dir");
            var installRoot = options?.InstallRoot ?? InstallRoot;
            var dataRoot = options?.DataRoot ?? DataRoot;
            // Shared-runtime layout: payload.zip carries app/, host/, runtime/
            // and installer/ side by side. Older dev layouts only have app/ and
            // host/, so the extra trees are optional and never break them.
            var payloadRoot = Directory.GetParent(Path.GetFullPath(appLayoutDir))!.FullName;
            var runtimeDir = Path.Combine(payloadRoot, "runtime");
            var installerDir = Path.Combine(payloadRoot, "installer");
            var connectorDir = Path.Combine(payloadRoot, "connector");
            var shellDir = Path.Combine(installRoot, "app");
            var hostDir = Path.Combine(installRoot, "host");
            var shellExe = Path.Combine(shellDir, "Gannet.Shell.exe");
            var hostExe = Path.Combine(hostDir, "Gannet.Host.exe");
            var startMenuDir = options?.InstallRoot is null ? StartMenuDir : Path.Combine(installRoot, "StartMenu");
            var desktopDir = options?.InstallRoot is null ? Environment.GetFolderPath(Environment.SpecialFolder.DesktopDirectory) : Path.Combine(installRoot, "Desktop");
            var appLnk = Path.Combine(startMenuDir, "Gannet.lnk");
            var uninstallLnk = Path.Combine(startMenuDir, "Uninstall Gannet.lnk");
            var desktopLnk = Path.Combine(desktopDir, "Gannet.lnk");
            var manifestPath = Path.Combine(dataRoot, "com.gannet.host.json");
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
                StopProcesses("Gannet.Shell", installRoot);
                StopProcesses("Gannet.Host", installRoot);
                StopProcesses("dotnet", installRoot);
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
            var runtimeManifest = Directory.Exists(runtimeDir)
                ? ComputeManifest(runtimeDir) : new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            var installerManifest = Directory.Exists(installerDir)
                ? ComputeManifest(installerDir) : new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            var connectorManifest = Directory.Exists(connectorDir)
                ? ComputeManifest(connectorDir) : new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            SweepStaleFiles(installRoot, appManifest, hostManifest, runtimeManifest, installerManifest, connectorManifest, log);
            DeployTree(appLayoutDir, shellDir, "app", log);
            DeployTree(hostLayoutDir, hostDir, "host", log);
            if (Directory.Exists(runtimeDir))
            {
                log.Add("deploy shared runtime (single copy for shell + host)");
                DeployTree(runtimeDir, Path.Combine(installRoot, "runtime"), "runtime", log);
            }
            if (Directory.Exists(installerDir))
            {
                DeployTree(installerDir, Path.Combine(installRoot, "installer"), "installer", log);
            }
            if (Directory.Exists(connectorDir))
            {
                log.Add("deploy browser connector (bundled extension sources)");
                DeployTree(connectorDir, Path.Combine(installRoot, "connector"), "connector", log);
            }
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
                SelfCopy(log, installerDir);
            }

            log.Add("2 native messaging host manifest");
            string idsText = null;
            if (options?.ExtensionIds != null)
            {
                idsText = JsonSerializer.Serialize(new { allowed_origins = options.ExtensionIds });
            }
            else
            {
                var idsFile = Path.Combine(dataRoot, "extension-ids.json");
                if (File.Exists(idsFile))
                {
                    try
                    {
                        idsText = File.ReadAllText(idsFile);
                        log.Add("extension ids: from " + idsFile);
                    }
                    catch
                    {
                        idsText = null;
                    }
                }
            }
            Directory.CreateDirectory(dataRoot);
            var manifestJson = BuildChromiumManifestJson(hostExe, idsText);
            if (!NativeMessagingHost.TryWriteManifestAtomic(manifestPath, manifestJson))
                throw new IOException("failed to write native messaging manifest: " + manifestPath);

            if (skipIntegration)
            {
                log.Add("shell integration skipped (sandbox): no registry writes, no shortcuts, no Run value, no uninstall entry");
            }
            else
            {
                log.Add("3 browser registration");
                var detected = new List<string>();
                if (ChromeDetected()) { log.Add("Chrome: detected"); detected.Add("chrome"); }
                else log.Add("Chrome: not detected, skipping");
                if (EdgeDetected()) { log.Add("Edge: detected"); detected.Add("edge"); }
                else log.Add("Edge: not detected, skipping");
                var regResult = RegisterBrowserHosts(manifestPath, detected, new WindowsNativeMessagingRegistry());
                if (!regResult.Success)
                    throw new InvalidOperationException("browser registration failed: " + regResult.Diagnostic);
                log.Add(regResult.Diagnostic);
                log.Add("4 shortcuts + autostart");
                TryFileDelete(LegacyDesktopLnk);
                try { if (Directory.Exists(LegacyStartMenuDir)) Directory.Delete(LegacyStartMenuDir, true); } catch { }
                Directory.CreateDirectory(startMenuDir);
                Shortcut.Create(shellExe, shellDir, "Gannet — Dives fast. Brings it back.", appLnk, shellExe,
                                Gannet.Core.NativeToast.NativeToastFacts.Aumid);
                Shortcut.Create(shellExe, shellDir, "Gannet — Dives fast. Brings it back.", desktopLnk, shellExe,
                                Gannet.Core.NativeToast.NativeToastFacts.Aumid);
                Shortcut.Create(Path.Combine(installRoot, "Gannet.Installer.exe"), installRoot, "Uninstall Gannet", uninstallLnk, Path.Combine(installRoot, "Gannet.Installer.exe"));
                SetRunValue();
                log.Add("5 apps list entry + recovery guide");
                SetUninstallEntry();
            }
            File.WriteAllText(recoveryDoc, RecoveryText());
            log.Add("install layout " + appLayoutDir + " + " + hostLayoutDir);
        }

        public static void Uninstall(bool synchronousDirDelete, List<string> log)
        {
            log.Add("stopping app components");
            StopProcesses("Gannet.Shell", InstallRoot);
            StopProcesses("Gannet.Host", InstallRoot);
            StopProcesses("dotnet", InstallRoot);
            log.Add("1 startup + shortcuts");
            ClearRunValue();
            if (Directory.Exists(StartMenuDir)) Directory.Delete(StartMenuDir, true);
            if (Directory.Exists(LegacyStartMenuDir)) Directory.Delete(LegacyStartMenuDir, true);
            TryFileDelete(DesktopLnk);
            TryFileDelete(LegacyDesktopLnk);
            log.Add("2 browser registration (both browsers, ours only)");
            var removeResult = RemoveBrowserHosts(ManifestPath, new WindowsNativeMessagingRegistry());
            log.Add(removeResult.Diagnostic);
            log.Add("3 manifest + install dir");
            TryFileDelete(ManifestPath);
            TryFileDelete(IdsFile);
            TryFileDelete(Path.Combine(DataRoot, "com.gannet.host.json"));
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
            var shellExe = Path.Combine(installRoot, "app", "Gannet.Shell.exe");
            var hostExe = Path.Combine(installRoot, "host", "Gannet.Host.exe");
            var startMenuDir = options?.InstallRoot is null ? StartMenuDir : Path.Combine(installRoot, "StartMenu");
            var appLnk = Path.Combine(startMenuDir, "Gannet.lnk");
            var uninstallLnk = Path.Combine(startMenuDir, "Uninstall Gannet.lnk");
            var manifestPath = Path.Combine(dataRoot, "com.gannet.host.json");
            var recoveryDoc = Path.Combine(installRoot, "README-recovery.md");
            bool skipIntegration = options?.SkipShellIntegration == true;

            Check(log, File.Exists(shellExe), "app exe deployed");
            Check(log, File.Exists(hostExe), "host exe deployed");
            if (File.Exists(Path.Combine(installRoot, "runtime", "dotnet.exe")))
                log.Add("PASS shared runtime deployed once (app + host launchers)");
            else
                log.Add("PASS-SKIP shared runtime (dev layout without runtime/)");
            Check(log, File.Exists(manifestPath), "NM manifest exists");
            if (File.Exists(manifestPath))
            {
                try
                {
                    var mf = JsonSerializer.Deserialize<HostManifest>(File.ReadAllText(manifestPath));
                    Check(log, mf != null && mf.Name == NmHostId, "manifest name");
                    Check(log, mf != null && mf.Path == hostExe, "manifest host path");
                    Check(log, mf != null && mf.AllowedOrigins != null
                        && mf.AllowedOrigins.Contains("chrome-extension://" + DefaultExtensionId() + "/")
                        && mf.AllowedOrigins.Contains(NativeMessagingHost.DefaultEdgeOrigin), "manifest allowed_origins");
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
                if (File.Exists(appLnk))
                {
                    try
                    {
                        Check(log, Shortcut.ReadAppUserModelId(appLnk) == Gannet.Core.NativeToast.NativeToastFacts.Aumid,
                            "start menu app shortcut AUMID");
                    }
                    catch (Exception ex)
                    {
                        log.Add("FAIL start menu app shortcut AUMID: " + ex.Message);
                    }
                }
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
            var connectorDir = Path.Combine(installRoot, "connector");
            if (Directory.Exists(connectorDir))
            {
                Check(log, File.Exists(Path.Combine(connectorDir, "chromium", "manifest.json")), "connector chromium manifest deployed");
                Check(log, File.Exists(Path.Combine(connectorDir, "firefox", "manifest.json")), "connector firefox manifest deployed");
            }
            else
            {
                log.Add("PASS-SKIP browser connector (legacy/dev layout without connector/)");
            }
            Check(log, File.Exists(recoveryDoc), "recovery guide shipped");
        }

        public static void VerifyUninstall(List<string> log)
        {
            var registry = new WindowsNativeMessagingRegistry();
            Check(log, !File.Exists(ManifestPath), "NM manifest removed");
            Check(log, !NativeMessagingRegistration.IsOwnedRegistration(registry.GetDefaultValue(ChromeNmKey), ManifestPath), "Chrome NM key removed");
            Check(log, !NativeMessagingRegistration.IsOwnedRegistration(registry.GetDefaultValue(EdgeNmKey), ManifestPath), "Edge NM key removed");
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

        static void StopProcesses(string name, string installRoot = null)
        {
            var rootPrefix = string.IsNullOrEmpty(installRoot)
                ? null
                : Path.GetFullPath(installRoot).TrimEnd(Path.DirectorySeparatorChar) + Path.DirectorySeparatorChar;
            foreach (var p in Process.GetProcessesByName(name))
            {
                try
                {
                    if (rootPrefix != null)
                    {
                        var modPath = p.MainModule?.FileName;
                        if (string.IsNullOrEmpty(modPath) || !Path.GetFullPath(modPath).StartsWith(rootPrefix, StringComparison.OrdinalIgnoreCase))
                            continue;
                    }
                    p.Kill(entireProcessTree: true);
                }
                catch { }
                finally { p.Dispose(); }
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
            HashSet<string> appManifest, HashSet<string> hostManifest,
            HashSet<string> runtimeManifest, HashSet<string> installerManifest,
            HashSet<string> connectorManifest, List<string> log)
        {
            foreach (var file in Directory.EnumerateFiles(installRoot, "*", SearchOption.AllDirectories))
            {
                var rel = Path.GetRelativePath(installRoot, file).Replace('\\', '/');
                var fromApp = rel.StartsWith("app/", StringComparison.OrdinalIgnoreCase);
                var fromHost = rel.StartsWith("host/", StringComparison.OrdinalIgnoreCase);
                var fromRuntime = rel.StartsWith("runtime/", StringComparison.OrdinalIgnoreCase);
                var fromInstaller = rel.StartsWith("installer/", StringComparison.OrdinalIgnoreCase);
                var fromConnector = rel.StartsWith("connector/", StringComparison.OrdinalIgnoreCase);
                if (fromApp && appManifest.Contains(rel.Substring(4))) continue;
                if (fromHost && hostManifest.Contains(rel.Substring(5))) continue;
                if (fromRuntime && runtimeManifest.Contains(rel.Substring(8))) continue;
                if (fromInstaller && installerManifest.Contains(rel.Substring(10))) continue;
                if (fromConnector && connectorManifest.Contains(rel.Substring(10))) continue;
                if (!fromApp && !fromHost && !fromRuntime && !fromInstaller && !fromConnector
                    && (string.Equals(rel, "Gannet.Installer.exe", StringComparison.OrdinalIgnoreCase)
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

        static void SelfCopy(List<string> log, string installerLayoutDir)
        {
            // A framework-dependent installer runs through dotnet.exe, so
            // Environment.ProcessPath is the runtime, not our exe. Prefer the
            // native launcher from the payload when it is available.
            var fromLayout = string.IsNullOrEmpty(installerLayoutDir)
                ? null : Path.Combine(installerLayoutDir, "Gannet.Installer.exe");
            var src = !string.IsNullOrEmpty(fromLayout) && File.Exists(fromLayout)
                ? fromLayout : Environment.ProcessPath;
            if (string.IsNullOrEmpty(src)) return;
            if (string.Equals(src, InstallerExe, StringComparison.OrdinalIgnoreCase))
            {
                log.Add("installer already in install root");
                return;
            }
            File.Copy(src, InstallerExe, true);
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
                k.SetValue("DisplayName", "Gannet Download Manager");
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

        public static string RecoveryText()
        {
            var b = new System.Text.StringBuilder();
            b.AppendLine("# Gannet integration recovery guide");
            b.AppendLine();
            b.AppendLine("Installed files (per-user, no admin):");
            b.AppendLine("- app: `" + ShellExe + "` (main app, capture pipe `Gannet.Capture.<UserSID>`, config `%LOCALAPPDATA%\\Gannet`)");
            b.AppendLine("- host: `" + HostExe + "` (native launcher -> `host\\Gannet.Host.dll`, registered as `" + NmHostId + "`)");
            b.AppendLine("- runtime: `runtime\\` (ONE private .NET 8 Desktop Runtime shared by app and host; launchers set `DOTNET_ROOT` and start `runtime\\dotnet.exe`)");
            b.AppendLine("- browser manifest: `" + ManifestPath + "` - HKCU keys point here:");
            b.AppendLine("  - `Software\\Google\\Chrome\\NativeMessagingHosts\\" + NmHostId + "`");
            b.AppendLine("  - `Software\\Microsoft\\Edge\\NativeMessagingHosts\\" + NmHostId + "`");
            b.AppendLine("- extension ids: `" + IdsFile + "` (optional: the published Edge connector works with no extension-ids.json; this file is only for additional developer/private extension ids)");
            b.AppendLine("- browser connector: `connector\\chromium` and `connector\\firefox`");
            b.AppendLine("  - Chrome/Edge/Opera/Brave/Vivaldi: load `connector\\chromium` once via the browser extensions page -> Developer mode -> Load unpacked -> select that folder.");
            b.AppendLine("  - Firefox: load `connector\\firefox\\manifest.json` via `about:debugging#/runtime/this-firefox` -> Load Temporary Add-on (unsigned, temporary until restart).");
            b.AppendLine("  - Store listings: when `connector\\links.json` has a real HTTPS store URL, the installer shows a one-click store button.");
            b.AppendLine();
            b.AppendLine("If clicking the browser action does nothing:");
            b.AppendLine("1. Start Gannet once (the capture listener runs inside the app).");
            b.AppendLine("2. Check the registry default value above points at this manifest, and the manifest `path` at the host exe.");
            b.AppendLine("3. Reinstall repairs all of the above in one pass (upgrade-style overwrite).");
            b.AppendLine();
            b.AppendLine("Uninstall: Start Menu > Gannet > Uninstall Gannet (or Windows Settings > Apps > Gannet).");
            b.AppendLine("Your downloads/journal/settings under `%LOCALAPPDATA%\\Gannet` are kept.");
            return b.ToString();
        }
    }
}

