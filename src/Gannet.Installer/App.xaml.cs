using System;
using System.Collections.Generic;
using System.IO;
using System.Runtime.InteropServices;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Media;
using Gannet.Core.Updates;
using Microsoft.Win32;

namespace Gannet.Installer
{
    public partial class App : Application
    {
        private static bool _lightTheme;
        public static string LayoutApp;
        public static string LayoutHost;
        public static string PayloadRoot;

        // Returns true when a usable package layout is present: explicit flags
        // or --payload-root (written by the native SetupGannet.exe bootstrap),
        // else extract the embedded product data from a legacy self-contained build.
        public static bool EnsureLayout(List<string> log)
        {
            if (!string.IsNullOrEmpty(PayloadRoot) && Directory.Exists(PayloadRoot))
            {
                LayoutApp = Path.Combine(PayloadRoot, "app");
                LayoutHost = Path.Combine(PayloadRoot, "host");
                if (File.Exists(Path.Combine(LayoutApp, "Gannet.Shell.exe"))
                    && File.Exists(Path.Combine(LayoutHost, "Gannet.Host.exe"))) return true;
                log.Add("payload-root layout incomplete");
                return false;
            }
            if (!string.IsNullOrEmpty(LayoutApp) && !string.IsNullOrEmpty(LayoutHost)) return true;
            var root = InstallerOps.ExtractEmbeddedPayload(log);
            if (root == null) return false;
            string app = Path.Combine(root, "app");
            string hst = Path.Combine(root, "host");
            if (!File.Exists(Path.Combine(app, "Gannet.Shell.exe")) || !File.Exists(Path.Combine(hst, "Gannet.Host.exe")))
            {
                log.Add("embedded payload layout incomplete");
                return false;
            }
            LayoutApp = app;
            LayoutHost = hst;
            return true;
        }

        protected override void OnStartup(StartupEventArgs e)
        {
            try { Environment.CurrentDirectory = Gannet.Core.Processes.SafeChildWorkingDirectory.Resolve(null); } catch { }
            // WP-M5 / REQ-SEC-013: harden DLL search order before any load.
            Gannet.Core.Security.ProcessHardening.ApplySafeDllSearchOrder();
            base.OnStartup(e);
            ApplyInstallerTheme();
            var a = new List<string>(e.Args);
            string Opt(string name)
            {
                int i = a.IndexOf(name);
                if (i >= 0 && i + 1 < a.Count) return OptString(a[i + 1]);
                return null;
            }
            bool Flag(string name) { return a.Contains(name); }
            string OptEq(string name)
            {
                foreach (var x in a)
                {
                    if (x.StartsWith(name + "=", StringComparison.OrdinalIgnoreCase))
                        return OptString(x.Substring(name.Length + 1));
                }
                return null;
            }
            if (a.Contains("--app-layout")) LayoutApp = Opt("--app-layout");
            if (a.Contains("--host-layout")) LayoutHost = Opt("--host-layout");
            if (a.Contains("--payload-root")) PayloadRoot = Opt("--payload-root");
            bool smokeInstall = Flag("--smoke-install") || Flag("--silent") || Flag("/SILENT") || Flag("/S") || Flag("-s") || Flag("--install");
            var silentMode = InstallerCommandLine.GetSilentMode(a);
            bool silentWithProgress = silentMode == InstallerSilentMode.SilentWithProgress;
            if (silentMode != InstallerSilentMode.None) smokeInstall = true;
            // TASK 0.65 (v2.0.2): deterministic test-harness entrypoint for the
            // changed-locked-file rename-swap. Runs the exact compiled Install
            // pipeline against <dir>\Gannet-Installer-Swap-Test, with all
            // process-kill and shell/registry effects skipped. Never touches
            // the production install root or the owner's profile.
            string smokeInstallDir = OptEq("--smoke-install-dir") ?? Opt("--smoke-install-dir");
            if (smokeInstallDir is { Length: > 0 }) smokeInstall = true;
            bool smokeUninstall = Flag("--smoke-uninstall");
            bool uninstall = Flag("--uninstall");
            bool removeLegacy = Flag("--remove-legacy");
            bool update = Flag("--update");
            string fromVersion = Opt("--from-version") ?? OptEq("--from-version");
            string toVersion = Opt("--to-version") ?? OptEq("--to-version");
            bool restart = Flag("--restart");
            string reportPath = Opt("--report");
            string updateSandboxRoot = Opt("--sandbox-root");
            string diagFinalPage = OptEq("--diag-final-page") ?? Opt("--diag-final-page");
            string diagBrowsers = OptEq("--diag-browsers") ?? Opt("--diag-browsers");
            bool hasDiagFinalPage = !string.IsNullOrWhiteSpace(diagFinalPage);
            if (!hasDiagFinalPage && (smokeInstall || smokeUninstall))
            {
                string report = Opt("--report")
                    ?? (smokeInstallDir is null
                        ? Path.Combine(Path.GetTempPath(), "gannet-inst-report.txt")
                        : Path.Combine(smokeInstallDir, "gannet-inst-swap-report.txt"));
                string sandboxRoot = Opt("--sandbox-root");
                var log = new List<string>();
                if (smokeInstallDir is { Length: > 0 })
                {
                    sandboxRoot = smokeInstallDir;
                    log.Add("smoke-install-dir: " + smokeInstallDir);
                }
                if (smokeInstall)
                {
                    if (smokeInstall && silentWithProgress)
                    {
                        _ = RunSilentWithProgressInstallAsync(log, report, sandboxRoot, smokeInstallDir);
                        return;
                    }
                    try
                    {
                        if (!EnsureLayout(log)) log.Add("INSTALL-FAIL: no usable layout");
                        else
                        {
                            // TASK 0.39 (AT-01): --sandbox-root <dir> runs the same
                            // Install + VerifyInstall logic against a disposable
                            // directory; process-kill and ALL shell/registry effects
                            // are skipped. Production paths are never touched.
                            var installRootForSmoke = sandboxRoot is null
                                ? null
                                : Path.Combine(sandboxRoot, smokeInstallDir is null ? "install" : "Gannet-Installer-Swap-Test");
                            if (smokeInstallDir is { Length: > 0 } && installRootForSmoke is not null)
                                log.Add("install root: " + installRootForSmoke);
                            InstallerOps.InstallOptions options = sandboxRoot is null
                                ? null
                                : new InstallerOps.InstallOptions(
                                    InstallRoot: installRootForSmoke,
                                    DataRoot: Path.Combine(sandboxRoot, "data"),
                                    SkipProcessKill: true,
                                    SkipShellIntegration: true);
                            InstallerOps.Install(LayoutApp, LayoutHost, log, options);
                            InstallerOps.VerifyInstall(log, options);
                            log.Add(sandboxRoot is null ? "INSTALL-OK" : "INSTALL-OK (sandbox)");
                        }
                    }
                    catch (Exception ex) { log.Add("INSTALL-FAIL: " + ex.Message); }
                }
                else
                {
                    try
                    {
                        InstallerOps.Uninstall(true, log);
                        InstallerOps.VerifyUninstall(log);
                        log.Add("UNINSTALL-OK");
                    }
                    catch (Exception ex) { log.Add("UNINSTALL-FAIL: " + ex.Message); }
                }
                try { File.WriteAllLines(report, log); } catch { }
                var fail = log.Exists(l => l.Contains("FAIL"));
                Shutdown(fail ? 1 : 0);
                return;
            }
            if (!hasDiagFinalPage && update && updateSandboxRoot != null)
            {
                RunSandboxUpdate(updateSandboxRoot, fromVersion, toVersion, restart, reportPath);
                return;
            }
            if (!hasDiagFinalPage && uninstall)
            {
                var log = new List<string>();
                try
                {
                    InstallerOps.Uninstall(false, log);
                    log.Add("UNINSTALL-DONE");
                }
                catch (Exception ex) { log.Add("UNINSTALL-FAIL: " + ex.Message); }
                try { File.WriteAllLines(Path.Combine(Path.GetTempPath(), "gannet-uninstall-log.txt"), log); } catch { }
                Shutdown(0);
                return;
            }
            if (!hasDiagFinalPage && removeLegacy)
            {
                var legacyLog = new List<string>();
                try { LegacyCleanup.RemoveLegacy(legacyLog); }
                catch (Exception ex) { legacyLog.Add("LEGACY-FAIL: " + ex.Message); }
                try { File.WriteAllLines(Path.Combine(Path.GetTempPath(), "gannet-legacy-cleanup.txt"), legacyLog); } catch { }
                Shutdown(legacyLog.Exists(l => l.Contains("FAIL")) ? 1 : 0);
                return;
            }
            var w = new MainWindow();
            if (_lightTheme)
            {
                try
                {
                    w.Icon = System.Windows.Media.Imaging.BitmapFrame.Create(new Uri("pack://application:,,,/gannet-logo-light.png"));
                }
                catch { }
            }
            w.SourceInitialized += (_, _) => ApplyGlassChrome(w);
            w.Show();
            if (hasDiagFinalPage)
            {
                w.ShowDiagFinalPage(diagFinalPage, diagBrowsers);
            }
            else if (update)
            {
                w.RunUpdateInstallAsync(fromVersion, toVersion, restart, reportPath);
            }
        }

        private sealed class SyncLogProgress : IProgress<InstallerProgress>
        {
            private readonly List<string> _log;
            private InstallerStage? _lastStage;
            private int _lastPercent = -100;

            public SyncLogProgress(List<string> log) => _log = log;

            public void Report(InstallerProgress p)
            {
                if (_lastStage != p.Stage || p.Percent - _lastPercent >= 10)
                {
                    _log.Add("PROGRESS " + p.Percent + "% " + p.Stage + " " + p.Message);
                    _lastStage = p.Stage;
                    _lastPercent = p.Percent;
                }
            }
        }

        private void RunSandboxUpdate(string sandboxRoot, string fromVersion, string toVersion, bool restart, string reportPath)
        {
            var log = new List<string>();
            var failed = false;
            string report;
            if (!string.IsNullOrWhiteSpace(reportPath))
            {
                report = reportPath;
            }
            else
            {
                try
                {
                    report = Path.Combine(Path.GetFullPath(sandboxRoot), "update-report.txt");
                }
                catch
                {
                    report = Path.Combine(Path.GetTempPath(), "gannet-sandbox-update-report.txt");
                }
            }

            try
            {
                if (!InstallerOps.TryResolveUpdateSandbox(sandboxRoot, out var paths, out var sandboxError))
                {
                    log.Add("UPDATE-FAIL: sandbox refused: " + sandboxError);
                    failed = true;
                }
                else
                {
                    log.Add("sandbox root: " + paths.SandboxRoot);
                    log.Add("sandbox install root: " + paths.InstallRoot);
                    log.Add("sandbox data root: " + paths.DataRoot);
                    if (!EnsureLayout(log))
                    {
                        log.Add("UPDATE-FAIL: no usable layout");
                        failed = true;
                    }
                    else
                    {
                        SemanticVersion installedOverride = InstallerOps.TryParseVersion(fromVersion, out var parsedFrom)
                            ? parsedFrom
                            : null;
                        SemanticVersion targetOverride = InstallerOps.TryParseVersion(toVersion, out var parsedTo)
                            ? parsedTo
                            : null;
                        var progress = new SyncLogProgress(log);
                        var tx = InstallerOps.InstallTransactional(LayoutApp, LayoutHost, log, progress,
                            installedOverride, targetOverride, paths);
                        if (!tx.Succeeded)
                        {
                            log.Add("UPDATE-FAIL: " + tx.ErrorCode + " " + tx.Reason);
                            failed = true;
                        }
                        else
                        {
                            InstallerOps.VerifyInstall(log, new InstallerOps.InstallOptions(
                                InstallRoot: paths.InstallRoot,
                                DataRoot: paths.DataRoot,
                                SkipProcessKill: true,
                                SkipShellIntegration: true));
                            if (log.Exists(l => l.Contains("FAIL", StringComparison.OrdinalIgnoreCase)))
                            {
                                log.Add("UPDATE-FAIL: verification reported failures");
                                failed = true;
                            }
                            else
                            {
                                log.Add("restart skipped (sandbox)");
                                log.Add("UPDATE-OK (sandbox)");
                            }
                        }
                    }
                }
            }
            catch (Exception ex)
            {
                log.Add("UPDATE-FAIL: " + ex.Message);
                failed = true;
            }

            try
            {
                var dir = Path.GetDirectoryName(report);
                if (!string.IsNullOrEmpty(dir))
                    Directory.CreateDirectory(dir);
                File.WriteAllLines(report, log);
            }
            catch { }

            Shutdown(failed ? 1 : 0);
        }

        private async Task RunSilentWithProgressInstallAsync(List<string> log, string report, string sandboxRoot, string smokeInstallDir)
        {
            ShutdownMode = ShutdownMode.OnExplicitShutdown;
            InstallerProgressWindow window = null;
            try
            {
                window = new InstallerProgressWindow();
                window.SourceInitialized += (_, _) => ApplyGlassChrome(window);
                window.Show();
            }
            catch
            {
                window = null;
            }

            IProgress<InstallerProgress> progress = new Progress<InstallerProgress>(p => window?.SetProgress(p));
            try
            {
                var ok = await Task.Run(() =>
                {
                    progress.Report(new InstallerProgress(InstallerStage.Preparing, 0, "Extracting files..."));
                    try
                    {
                        if (!EnsureLayout(log))
                        {
                            log.Add("INSTALL-FAIL: no usable layout");
                            return false;
                        }
                        var installRootForSmoke = sandboxRoot is null
                            ? null
                            : Path.Combine(sandboxRoot, smokeInstallDir is null ? "install" : "Gannet-Installer-Swap-Test");
                        if (smokeInstallDir is { Length: > 0 } && installRootForSmoke is not null)
                            log.Add("install root: " + installRootForSmoke);
                        InstallerOps.InstallOptions options = sandboxRoot is null
                            ? null
                            : new InstallerOps.InstallOptions(
                                InstallRoot: installRootForSmoke,
                                DataRoot: Path.Combine(sandboxRoot, "data"),
                                SkipProcessKill: true,
                                SkipShellIntegration: true);
                        InstallerOps.Install(LayoutApp, LayoutHost, log, options, progress);
                        InstallerOps.VerifyInstall(log, options);
                        log.Add(sandboxRoot is null ? "INSTALL-OK" : "INSTALL-OK (sandbox)");
                        return !log.Exists(l => l.Contains("FAIL"));
                    }
                    catch (Exception ex)
                    {
                        log.Add("INSTALL-FAIL: " + ex.Message);
                        return false;
                    }
                });
                progress.Report(ok
                    ? new InstallerProgress(InstallerStage.Completed, 100, "Completing installation")
                    : new InstallerProgress(InstallerStage.Failed, 100, "Installation failed"));
            }
            catch (Exception ex)
            {
                log.Add("INSTALL-FAIL: " + ex.Message);
                progress.Report(new InstallerProgress(InstallerStage.Failed, 100, "Installation failed"));
            }
            finally
            {
                try { File.WriteAllLines(report, log); } catch { }
                var exitCode = log.Exists(l => l.Contains("FAIL")) ? 1 : 0;
                try { Environment.ExitCode = exitCode; } catch { }
                try { window?.CompleteAndClose(); } catch { }
                try { Shutdown(exitCode); } catch { }
            }
        }

        private void ApplyInstallerTheme()
        {
            var light = false;
            try
            {
                using var key = Registry.CurrentUser.OpenSubKey(@"Software\Microsoft\Windows\CurrentVersion\Themes\Personalize");
                light = Convert.ToInt32(key?.GetValue("AppsUseLightTheme", 0)) != 0;
            }
            catch { /* use the dark glass fallback when the OS setting is unavailable */ }
            _lightTheme = light;

            Color C(string value) => (Color)ColorConverter.ConvertFromString(value);
            Resources["GlassCanvas0"] = new SolidColorBrush(C(light ? "#FFF7F8FA" : "#FF000000"));
            Resources["GlassCanvas1"] = new SolidColorBrush(C(light ? "#FFE6E8EB" : "#FF000000"));
            Resources["GlassCanvasGradient"] = Gradient(
                light ? "#F7F8FA" : "#000000", light ? "#EEF0F2" : "#000000", light ? "#E6E8EB" : "#000000");
            Resources["GlassCardBrush"] = Gradient(
                light ? "#F8FFFFFF" : "#000000", light ? "#E8FFFFFF" : "#000000", light ? "#D4FFFFFF" : "#000000");
            Resources["GlassBorderBrush"] = Gradient(
                light ? "#FFFFFFFF" : "#66FFFFFF", light ? "#BFC3C9" : "#36FFFFFF", light ? "#66808080" : "#1CFFFFFF");
            Resources["GlassPrimaryBrush"] = Gradient(light ? "#FF565B64" : "#FF000000", light ? "#FF4B5058" : "#FF000000", light ? "#FF41454C" : "#FF000000", horizontal: true);
            Resources["GlassPrimaryHoverBrush"] = Gradient(light ? "#FF41454C" : "#1EFFFFFF", light ? "#FF363A41" : "#14FFFFFF", light ? "#FF2E3238" : "#0FFFFFFF", horizontal: true);
            Resources["TextPrimaryBrush"] = new SolidColorBrush(C(light ? "#FF191C20" : "#FFFFFFFF"));
            Resources["TextSecondaryBrush"] = new SolidColorBrush(C(light ? "#FF5B626B" : "#FFA7AFBC"));
            Resources["TextMutedBrush"] = new SolidColorBrush(C(light ? "#FF747B84" : "#FF6B7482"));
            Resources["InputBrush"] = new SolidColorBrush(C(light ? "#F7FFFFFF" : "#FF000000"));
            Resources["GlassButtonBrush"] = new SolidColorBrush(C(light ? "#E8FFFFFF" : "#FF000000"));
            Resources["GlassButtonHoverBrush"] = new SolidColorBrush(C(light ? "#F0ECEEF0" : "#2EFFFFFF"));
            Resources["ModalSecondaryBorderBrush"] = new SolidColorBrush(C(light ? "#26000000" : "#3AFFFFFF"));
            Resources["GannetLogoImage"] = Resources[light ? "GannetLightLogoImage" : "GannetDarkLogoImage"];
        }

        private static LinearGradientBrush Gradient(string first, string middle, string last, bool horizontal = false)
        {
            var brush = new LinearGradientBrush
            {
                StartPoint = new Point(0, 0),
                EndPoint = horizontal ? new Point(1, 0) : new Point(0, 1)
            };
            brush.GradientStops.Add(new GradientStop((Color)ColorConverter.ConvertFromString(first), 0));
            brush.GradientStops.Add(new GradientStop((Color)ColorConverter.ConvertFromString(middle), 0.55));
            brush.GradientStops.Add(new GradientStop((Color)ColorConverter.ConvertFromString(last), 1));
            return brush;
        }

        // Liquid Glass: acrylic system backdrop + dark frame + rounded corners.
        // Every install window born here gets the same treatment.
        internal static void ApplyGlassChrome(Window window)
        {
            try
            {
                var handle = new System.Windows.Interop.WindowInteropHelper(window).Handle;
                if (handle == IntPtr.Zero) return;
                var dark = _lightTheme ? 0 : 1;
                var corner = 2;
                var acrylic = 3;
                var noBorder = unchecked((int)0xFFFFFFFE);
                var caption = _lightTheme ? unchecked((int)0x00F0F1F3) : 0x00141619;
                var captionText = _lightTheme ? 0x00191C20 : 0x00F2F4F7;
                DwmSetWindowAttribute(handle, 20, ref dark, sizeof(int));   // immersive dark
                DwmSetWindowAttribute(handle, 35, ref caption, sizeof(int));
                DwmSetWindowAttribute(handle, 36, ref captionText, sizeof(int));
                DwmSetWindowAttribute(handle, 33, ref corner, sizeof(int)); // round corners
                DwmSetWindowAttribute(handle, 34, ref noBorder, sizeof(int));
                DwmSetWindowAttribute(handle, 38, ref acrylic, sizeof(int)); // DWMSBT_TRANSIENTWINDOW
            }
            catch { /* older Windows: translucent fills still read as glass */ }
        }

        [DllImport("dwmapi.dll", PreserveSig = true)]
        private static extern int DwmSetWindowAttribute(IntPtr hwnd, int attribute, ref int value, int size);

        static string OptString(string s) { return s; }
    }
}

