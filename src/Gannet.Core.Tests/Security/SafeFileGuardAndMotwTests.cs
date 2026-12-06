using System.Diagnostics;
using System.Security;
using Gannet.Core.Security;
using Xunit;

namespace Gannet.Core.Tests.Security;

public class SafeFileGuardAndMotwTests
{
    private static string NewTempRoot()
    {
        var root = Path.Combine(Path.GetTempPath(), "gannet-wp13-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(root);
        return root;
    }

    [Fact]
    public void PathTraversal_AndSiblingPrefix_AreRejected()
    {
        var root = NewTempRoot();
        try
        {
            var allowed = Path.Combine(root, "Root");
            Directory.CreateDirectory(allowed);
            var guard = new SafeFileGuard();
            Assert.Throws<SecurityException>(() => guard.ValidatePathWithinRoot(allowed, Path.Combine(allowed, "..", "Outside", "x.bin")));
            Assert.Throws<SecurityException>(() => guard.ValidatePathWithinRoot(allowed, Path.Combine(root, "RootEvil", "x.bin")));
        }
        finally { try { Directory.Delete(root, true); } catch { } }
    }

    [Fact]
    public void RealNtfsJunction_IsRejectedByBothChecks()
    {
        if (!OperatingSystem.IsWindows()) return;
        var root = NewTempRoot();
        try
        {
            var allowed = Path.Combine(root, "Root");
            var outside = Path.Combine(root, "Outside");
            Directory.CreateDirectory(allowed);
            Directory.CreateDirectory(outside);
            var junction = Path.Combine(allowed, "link");

            var psi = new ProcessStartInfo("cmd.exe", $"/c mklink /J \"{junction}\" \"{outside}\"")
            { UseShellExecute = false, RedirectStandardOutput = true, RedirectStandardError = true, CreateNoWindow = true };
            using var proc = Process.Start(psi)!;
            proc.WaitForExit(5000);
            if (!Directory.Exists(junction)) return; // environment cannot create junctions: nothing to assert

            var guard = new SafeFileGuard();
            Assert.Throws<SecurityException>(() => guard.AssertNoReparsePointsInPath(allowed, Path.Combine(junction, "x.bin")));
            Assert.Throws<SecurityException>(() => guard.OpenSafeFileStream(allowed, Path.Combine(junction, "x.bin"),
                FileMode.Create, FileAccess.Write, FileShare.None));
        }
        finally { try { Directory.Delete(root, true); } catch { } }
    }

    [Fact]
    public async Task MotwWriter_WritesZone3_WithoutLeakingSecretsInUrl()
    {
        if (!OperatingSystem.IsWindows()) return;
        var root = NewTempRoot();
        try
        {
            var file = Path.Combine(root, "payload.exe");
            await File.WriteAllTextAsync(file, "MZ");
            var writer = new MotwWriter();
            var host = new Uri("https://private.example.com/download?token=SUPERSECRET&x=1");
            var referrer = new Uri("https://user:PASSWORD@ref.example.com/secret/path?q=TOPSECRET");
            var result = await writer.WriteInternetZoneAsync(file, host, referrer);
            Assert.True(result.Status == MotwWriteStatus.Written, $"MOTW write failed: {result.Detail}");

            Assert.Equal(3, await writer.ReadZoneIdAsync(file));
            var adsBytes = await File.ReadAllBytesAsync(file + ":Zone.Identifier");
            var ads = System.Text.Encoding.UTF8.GetString(adsBytes);
            Assert.Contains("ZoneId=3", ads);
            Assert.DoesNotContain("SUPERSECRET", ads);
            Assert.DoesNotContain("PASSWORD", ads);
            Assert.DoesNotContain("TOPSECRET", ads);
            Assert.DoesNotContain("/secret/path", ads);
            Assert.Contains("https://private.example.com:443/", ads);
        }
        finally { try { Directory.Delete(root, true); } catch { } }
    }
}
