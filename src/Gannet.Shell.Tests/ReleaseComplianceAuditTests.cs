using System.Diagnostics;
using System.IO;
using System.Net;
using System.Net.Http;
using System.Text.RegularExpressions;
using Gannet.Core.BrowserBridge;
using Gannet.Core.Diagnostics;
using Gannet.Core.Persistence;
using Gannet.Core.Schedules;
using Gannet.Core.Updates;
using Gannet.Shell.Services;
using Xunit;

namespace Gannet.Shell.Tests;

/// <summary>
/// WP-M6: deterministic, offline release-compliance gates. These tests guard
/// the product principles and must never make an external network request.
/// </summary>
public class ReleaseComplianceAuditTests
{
    private static string RepoRoot => Path.GetFullPath(
        Path.Combine(AppContext.BaseDirectory, "..", "..", "..", "..", ".."));

    private static IEnumerable<string> ProductionFiles(params string[] roots)
    {
        foreach (var root in roots)
        {
            var dir = Path.Combine(RepoRoot, root);
            if (!Directory.Exists(dir)) continue;
            foreach (var file in Directory.EnumerateFiles(dir, "*", SearchOption.AllDirectories))
            {
                var relative = Path.GetRelativePath(RepoRoot, file).Replace('\\', '/');
                if (relative.Contains("/bin/") || relative.Contains("/obj/")
                    || relative.Contains(".Tests/")) continue;
                if (!file.EndsWith(".cs", StringComparison.OrdinalIgnoreCase)
                    && !file.EndsWith(".js", StringComparison.OrdinalIgnoreCase)
                    && !file.EndsWith(".mjs", StringComparison.OrdinalIgnoreCase)
                    && !file.EndsWith(".json", StringComparison.OrdinalIgnoreCase)
                    && !file.EndsWith(".xaml", StringComparison.OrdinalIgnoreCase)
                    && !file.EndsWith(".resx", StringComparison.OrdinalIgnoreCase)
                    && !file.EndsWith(".csproj", StringComparison.OrdinalIgnoreCase)) continue;
                yield return file;
            }
        }
    }

    private static bool IsDefensiveDenylistLine(string line)
        => line.Contains("includes(", StringComparison.OrdinalIgnoreCase)
           || line.Contains("indexOf(", StringComparison.OrdinalIgnoreCase)
           || line.Contains("denylist", StringComparison.OrdinalIgnoreCase)
           || line.Contains("blocklist", StringComparison.OrdinalIgnoreCase)
           || line.Contains("forbidden", StringComparison.OrdinalIgnoreCase)
           || line.Contains("banned", StringComparison.OrdinalIgnoreCase);

    private sealed class CountingHandler : HttpMessageHandler
    {
        public int CallCount { get; private set; }
        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request,
            CancellationToken cancellationToken)
        {
            CallCount++;
            return Task.FromResult(new HttpResponseMessage(HttpStatusCode.NoContent));
        }
    }

    private sealed class FrozenClock : TimeProvider
    {
        public DateTimeOffset Now { get; set; } = new(2026, 11, 26, 12, 0, 0, TimeSpan.Zero);
        public override DateTimeOffset GetUtcNow() => Now;
    }

    // 1
    [Fact]
    public void ZeroTelemetry_StaticCodebaseAudit_ContainsNoAnalyticsOrLicensingSdks()
    {
        var banned = new[]
        {
            "google-analytics", "googletagmanager", "applicationinsights", "appcenter.ms", "sentry.io",
            "mixpanel", "amplitude.com", "segment.io", "posthog", "datadoghq",
            "trialExpired", "activationKey", "enterSerial", "licenseServer"
        };
        var violations = new List<string>();
        foreach (var file in ProductionFiles("src/Gannet.Core", "src/Gannet.Shell", "src/Gannet.Host",
                     "src/Gannet.Installer", "extension", "extension-firefox"))
        {
            var lines = File.ReadAllLines(file);
            for (var i = 0; i < lines.Length; i++)
            {
                if (IsDefensiveDenylistLine(lines[i])) continue;
                foreach (var term in banned)
                    if (lines[i].Contains(term, StringComparison.OrdinalIgnoreCase))
                        violations.Add($"{Path.GetRelativePath(RepoRoot, file)}:{i + 1} -> {term}");
            }
        }
        Assert.Empty(violations);
    }

    // 2
    [Fact]
    public async Task ZeroTelemetry_RuntimeColdBootAudit_InitiatesZeroOutboundNetworkRequests()
    {
        var root = Path.Combine(Path.GetTempPath(), "gannet-wp-m6-boot-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(root);
        try
        {
            Assert.False(UpdatePolicyState.Default.AutoCheckEnabled);
            var store = new AtomicJsonStore(new PersistenceOptions { DataRootPath = root });
            var clock = new FrozenClock();
            var handler = new CountingHandler();
            var verifier = new UpdateVerifier(new Dictionary<string, byte[]>(), clock);
            var updates = new UpdateClient(verifier, store,
                client: new HttpClient(handler), timeProvider: clock);
            await updates.InitializeAsync();

            var core = new ShellCoreServices();
            await core.InitializeAsync(root);
            try
            {
                await core.Schedules.EvaluateNowAsync();
                var health = await core.Health.RunAsync();
                Assert.NotNull(health);
                Assert.Empty(core.Schedules.GetSchedules());
                Assert.Empty(core.Requests);
                Assert.False(updates.ShouldRunScheduledCheck(clock.Now.AddDays(30)));
                Assert.Equal(0, handler.CallCount);
            }
            finally { await core.ShutdownAsync(); }
        }
        finally { try { Directory.Delete(root, true); } catch { } }
    }

    // 3
    [Fact]
    public void CleanRoomAndFreeForever_ProductionUiAudit_ContainsZeroIdmBrandingOrPaywallStrings()
    {
        var banned = new[]
        {
            "Tonec", "Internet Download Manager", "IDMan.exe", "Buy Now", "Upgrade to Pro",
            "Trial Days Remaining", "Enter Registration Key", "Activate License"
        };
        var violations = new List<string>();
        foreach (var file in ProductionFiles("src/Gannet.Shell", "extension", "extension-firefox"))
        {
            if (!file.EndsWith(".xaml", StringComparison.OrdinalIgnoreCase)
                && !file.EndsWith(".resx", StringComparison.OrdinalIgnoreCase)
                && !file.EndsWith(".json", StringComparison.OrdinalIgnoreCase)) continue;
            var text = File.ReadAllText(file);
            foreach (var term in banned)
                if (text.Contains(term, StringComparison.OrdinalIgnoreCase))
                    violations.Add($"{Path.GetRelativePath(RepoRoot, file)} -> {term}");
        }
        Assert.Empty(violations);
    }

    // 4
    [Fact]
    public void SecurityInvariants_ZeroGlobalTlsBypass_AndAllExecutableManifestsAreAsInvoker()
    {
        var bypass = new Regex(
            @"DangerousAcceptAnyServerCertificateValidator|ServerCertificateCustomValidationCallback\s*=\s*\([^)]*\)\s*=>\s*true",
            RegexOptions.IgnoreCase);
        var violations = new List<string>();
        foreach (var file in ProductionFiles("src/Gannet.Core", "src/Gannet.Shell",
                     "src/Gannet.Host", "src/Gannet.Installer"))
        {
            if (!file.EndsWith(".cs", StringComparison.OrdinalIgnoreCase)) continue;
            var lines = File.ReadAllLines(file);
            for (var i = 0; i < lines.Length; i++)
                if (bypass.IsMatch(lines[i]))
                    violations.Add($"{Path.GetRelativePath(RepoRoot, file)}:{i + 1}");
        }
        Assert.Empty(violations);

        foreach (var manifest in new[]
                 {
                     "src/Gannet.Shell/app.manifest", "src/Gannet.Installer/app.manifest",
                     "src/Gannet.Host/app.manifest"
                 })
        {
            var path = Path.Combine(RepoRoot, manifest);
            Assert.True(File.Exists(path), manifest);
            var text = File.ReadAllText(path);
            Assert.Contains("level=\"asInvoker\"", text);
            Assert.Contains("uiAccess=\"false\"", text);
            Assert.DoesNotContain("requireAdministrator", text, StringComparison.OrdinalIgnoreCase);
            Assert.DoesNotContain("highestAvailable", text, StringComparison.OrdinalIgnoreCase);
        }
    }

    // 5
    [Fact]
    public void CoreIsolationAndSecretHygiene_ZeroWpfInCore_AndZeroTrackedPrivateKeys()
    {
        var wpf = new[] { "System.Windows", "PresentationFramework", "PresentationCore", "WindowsBase", "UseWPF" };
        var violations = new List<string>();
        foreach (var file in ProductionFiles("src/Gannet.Core"))
        {
            // Only code and project references matter: .resx boilerplate names
            // System.Windows.Forms in its reader/writer resheader by design.
            if (!file.EndsWith(".cs", StringComparison.OrdinalIgnoreCase)
                && !file.EndsWith(".csproj", StringComparison.OrdinalIgnoreCase)) continue;
            var text = File.ReadAllText(file);
            foreach (var term in wpf)
                if (text.Contains(term, StringComparison.OrdinalIgnoreCase))
                    violations.Add($"{Path.GetRelativePath(RepoRoot, file)} -> {term}");
        }
        Assert.Empty(violations);

        var psi = new ProcessStartInfo("git", "ls-files")
        {
            WorkingDirectory = RepoRoot,
            RedirectStandardOutput = true,
            RedirectStandardError = true,
            UseShellExecute = false
        };
        using var process = Process.Start(psi) ?? throw new InvalidOperationException("git ls-files failed");
        var output = process.StandardOutput.ReadToEnd();
        process.WaitForExit(TimeSpan.FromSeconds(30));
        var keys = output.Split('\n', StringSplitOptions.RemoveEmptyEntries)
            .Where(f => f.EndsWith(".pem", StringComparison.OrdinalIgnoreCase)
                        || f.EndsWith(".pfx", StringComparison.OrdinalIgnoreCase)
                        || f.EndsWith(".p12", StringComparison.OrdinalIgnoreCase)
                        || f.EndsWith(".key", StringComparison.OrdinalIgnoreCase)
                        || f.EndsWith(".snk", StringComparison.OrdinalIgnoreCase))
            .ToArray();
        Assert.Empty(keys);
    }

    // 6
    [Fact]
    public void AllFourLiveExtensionAndHostManifests_PassStrictSecurityAuditWithZeroFindings()
    {
        static void AssertClean(Gannet.Core.BrowserBridge.ManifestAuditReport report, string name)
        {
            var findings = report.Findings
                .Where(f => f.Severity is Gannet.Core.BrowserBridge.ManifestAuditSeverity.Warning
                            or Gannet.Core.BrowserBridge.ManifestAuditSeverity.Critical)
                .Select(f => $"{f.Code}: {f.Message}")
                .ToArray();
            Assert.True(findings.Length == 0, $"{name}: {string.Join(" | ", findings)}");
        }

        // extension/ is committed source; extension-firefox/ is generated build
        // output (gitignored) that CI and packaging regenerate from extension/, so
        // it is audited whenever the generated tree is present.
        var generated = Directory.Exists(Path.Combine(RepoRoot, "extension-firefox"));
        var hosts = new List<string> { "extension/com.gannet.host.json" };
        var extensions = new List<string> { "extension/manifest.json" };
        if (generated)
        {
            hosts.Add("extension-firefox/com.gannet.host.json");
            extensions.Add("extension-firefox/manifest.json");
        }

        foreach (var host in hosts)
            AssertClean(ExtensionAndHostManifestValidator.AuditHostManifestFile(
                Path.Combine(RepoRoot, host)), host);
        foreach (var extension in extensions)
            AssertClean(ExtensionAndHostManifestValidator.ValidateExtensionManifest(
                File.ReadAllText(Path.Combine(RepoRoot, extension))), extension);
    }
}
