using System;
using System.Collections.Generic;

namespace Gannet.Installer
{
    internal enum InstallerSilentMode
    {
        None,
        Silent,
        SilentWithProgress
    }

    internal static class InstallerCommandLine
    {
        public static InstallerSilentMode GetSilentMode(IEnumerable<string> args)
        {
            if (args == null)
                return InstallerSilentMode.None;

            bool hasSilent = false;
            foreach (var arg in args)
            {
                if (arg == null)
                    continue;
                if (string.Equals(arg, "--silent-with-progress", StringComparison.Ordinal) ||
                    string.Equals(arg, "/silent-with-progress", StringComparison.Ordinal))
                {
                    return InstallerSilentMode.SilentWithProgress;
                }
                if (string.Equals(arg, "--silent", StringComparison.Ordinal) ||
                    string.Equals(arg, "/SILENT", StringComparison.Ordinal) ||
                    string.Equals(arg, "/S", StringComparison.Ordinal) ||
                    string.Equals(arg, "-s", StringComparison.Ordinal) ||
                    string.Equals(arg, "--install", StringComparison.Ordinal))
                {
                    hasSilent = true;
                }
            }

            return hasSilent ? InstallerSilentMode.Silent : InstallerSilentMode.None;
        }
    }
}
