using System.Diagnostics;
using Gannet.Core.Processes;

namespace Gannet.Shell.Services;

public static class SupportUrls
{
    public const string BuyMeACoffee = "https://buymeacoffee.com/akash_billawa";
    public const string GitHubRepo = "https://github.com/Akash-billawa/Gannet";
}

public interface IUrlLauncher
{
    bool Open(string url);
}

public sealed class SystemUrlLauncher : IUrlLauncher
{
    public bool Open(string url)
    {
        try
        {
            Process.Start(SafeChildWorkingDirectory.Apply(new ProcessStartInfo(url) { UseShellExecute = true }));
            return true;
        }
        catch
        {
            return false;
        }
    }
}
