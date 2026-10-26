using System;
using System.Collections.Generic;
using System.IO;
using System.Windows;

namespace ReaDM.Installer
{
    public partial class App : Application
    {
        public static string LayoutApp;
        public static string LayoutHost;

        // Returns true when a usable package layout is present: explicit flags win, else extract the embedded product data.
        public static bool EnsureLayout(List<string> log)
        {
            if (!string.IsNullOrEmpty(LayoutApp) && !string.IsNullOrEmpty(LayoutHost)) return true;
            var root = InstallerOps.ExtractEmbeddedPayload(log);
            if (root == null) return false;
            string app = Path.Combine(root, "app");
            string hst = Path.Combine(root, "host");
            if (!File.Exists(Path.Combine(app, "ReaDM.Shell.exe")) || !File.Exists(Path.Combine(hst, "ReaDM.Host.exe")))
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
            base.OnStartup(e);
            var a = new List<string>(e.Args);
            string Opt(string name)
            {
                int i = a.IndexOf(name);
                if (i >= 0 && i + 1 < a.Count) return OptString(a[i + 1]);
                return null;
            }
            bool Flag(string name) { return a.Contains(name); }
            if (a.Contains("--app-layout")) LayoutApp = Opt("--app-layout");
            if (a.Contains("--host-layout")) LayoutHost = Opt("--host-layout");
            bool smokeInstall = Flag("--smoke-install");
            bool smokeUninstall = Flag("--smoke-uninstall");
            bool uninstall = Flag("--uninstall");
            if (smokeInstall || smokeUninstall)
            {
                string report = Opt("--report") ?? Path.Combine(Path.GetTempPath(), "readm-inst-report.txt");
                var log = new List<string>();
                if (smokeInstall)
                {
                    try
                    {
                        if (!EnsureLayout(log)) log.Add("INSTALL-FAIL: no usable layout");
                        else
                        {
                            InstallerOps.Install(LayoutApp, LayoutHost, log);
                            InstallerOps.VerifyInstall(log);
                            log.Add("INSTALL-OK");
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
            if (uninstall)
            {
                var log = new List<string>();
                try
                {
                    InstallerOps.Uninstall(false, log);
                    log.Add("UNINSTALL-DONE");
                }
                catch (Exception ex) { log.Add("UNINSTALL-FAIL: " + ex.Message); }
                try { File.WriteAllLines(Path.Combine(Path.GetTempPath(), "readm-uninstall-log.txt"), log); } catch { }
                Shutdown(0);
                return;
            }
            var w = new MainWindow();
            w.Show();
        }

        static string OptString(string s) { return s; }
    }
}
