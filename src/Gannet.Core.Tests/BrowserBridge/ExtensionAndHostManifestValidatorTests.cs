using Gannet.Core.BrowserBridge;
using Xunit;

namespace Gannet.Core.Tests.BrowserBridge;

public class ExtensionAndHostManifestValidatorTests
{
    private const string ValidHost = """
        {
          "name": "com.gannet.host",
          "type": "stdio",
          "path": "C:\\Program Files\\Gannet\\host.exe",
          "allowed_origins": ["chrome-extension://aaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaa/"],
          "allowed_extensions": ["gannet@gannet.app"]
        }
        """;

    private const string ValidMv3 = """
        {
          "manifest_version": 3,
          "permissions": ["nativeMessaging"],
          "host_permissions": ["https://cdn.test/*"],
          "optional_host_permissions": ["<all_urls>"],
          "content_security_policy": { "extension_pages": "script-src 'self'; object-src 'self'" }
        }
        """;

    [Fact]
    public void NativeHostManifest_AcceptsPinnedOriginsAndRejectsWildcardsAndBadFields()
    {
        var valid = ExtensionAndHostManifestValidator.ValidateNativeHostManifest(ValidHost);
        Assert.NotNull(valid);
        Assert.Equal("stdio", valid!.Type);
        Assert.Single(valid.AllowedOrigins);
        Assert.Single(valid.AllowedExtensions);

        Assert.Null(ExtensionAndHostManifestValidator.ValidateNativeHostManifest(
            ValidHost.Replace("com.gannet.host", "Bad-Name")));
        Assert.Null(ExtensionAndHostManifestValidator.ValidateNativeHostManifest(
            ValidHost.Replace("\"stdio\"", "\"socket\"")));
        Assert.Null(ExtensionAndHostManifestValidator.ValidateNativeHostManifest(
            ValidHost.Replace("C:\\\\Program Files\\\\Gannet\\\\host.exe", "host.exe")));
        Assert.Null(ExtensionAndHostManifestValidator.ValidateNativeHostManifest(
            ValidHost.Replace("chrome-extension://aaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaa/", "*")));
        Assert.Null(ExtensionAndHostManifestValidator.ValidateNativeHostManifest(
            ValidHost.Replace("gannet@gannet.app", "*")));
        Assert.Null(ExtensionAndHostManifestValidator.ValidateNativeHostManifest(
            ValidHost.Replace("chrome-extension://aaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaa/", "chrome-extension://AAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAA/")));
        Assert.Null(ExtensionAndHostManifestValidator.ValidateNativeHostManifest(
            ValidHost.Replace("\"allowed_origins\": [\"chrome-extension://aaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaa/\"]",
                "\"allowed_origins\": []")));
    }

    [Fact]
    public void ExtensionManifest_EnforcesMv3LeastPrivilegeAndStrictCsp()
    {
        Assert.True(ExtensionAndHostManifestValidator.ValidateExtensionManifest(ValidMv3).IsClean);

        var mv2 = ExtensionAndHostManifestValidator.ValidateExtensionManifest(
            ValidMv3.Replace("\"manifest_version\": 3", "\"manifest_version\": 2"));
        Assert.Contains(mv2.Findings, f => f.Code == "MV3_REQUIRED");

        var allUrls = ExtensionAndHostManifestValidator.ValidateExtensionManifest(
            ValidMv3.Replace("\"https://cdn.test/*\"", "\"<all_urls>\""));
        Assert.Contains(allUrls.Findings, f => f.Code == "ALL_URLS_REQUIRED");

        var debuggerPermission = ExtensionAndHostManifestValidator.ValidateExtensionManifest(
            ValidMv3.Replace("\"nativeMessaging\"", "\"debugger\""));
        Assert.Contains(debuggerPermission.Findings, f => f.Code == "DANGEROUS_PERMISSION");

        var unsafeCsp = ExtensionAndHostManifestValidator.ValidateExtensionManifest(
            ValidMv3.Replace("script-src 'self'", "script-src 'self' 'unsafe-eval'"));
        Assert.Contains(unsafeCsp.Findings, f => f.Code == "CSP_UNSAFE");
    }

    [Fact]
    public void BrowserSpecificHostManifests_AndLeastPrivilegeCookies_AreValidated()
    {
        const string chromium = """
            {"name":"com.gannet.host","type":"stdio","path":"C:\\host.exe",
             "allowed_origins":["chrome-extension://aaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaa/"]}
            """;
        const string firefox = """
            {"name":"com.gannet.host","type":"stdio","path":"C:\\host.exe",
             "allowed_extensions":["gannet@gannet.app"]}
            """;
        Assert.NotNull(ExtensionAndHostManifestValidator.ValidateNativeHostManifest(
            chromium, NativeHostTargetBrowser.Chromium));
        Assert.NotNull(ExtensionAndHostManifestValidator.ValidateNativeHostManifest(
            firefox, NativeHostTargetBrowser.Firefox));
        Assert.Null(ExtensionAndHostManifestValidator.ValidateNativeHostManifest(
            chromium, NativeHostTargetBrowser.Firefox));
        Assert.Null(ExtensionAndHostManifestValidator.ValidateNativeHostManifest(
            firefox, NativeHostTargetBrowser.Chromium));

        var optionalCookies = ExtensionAndHostManifestValidator.ValidateExtensionManifest("""
            {"manifest_version":3,"optional_permissions":["cookies"],
             "host_permissions":["https://cdn.test/*"]}
            """);
        Assert.Empty(optionalCookies.Findings);

        var requiredCookies = ExtensionAndHostManifestValidator.ValidateExtensionManifest("""
            {"manifest_version":3,"permissions":["cookies","tabs"],
             "host_permissions":["https://cdn.test/*"]}
            """);
        Assert.True(requiredCookies.IsClean);
        Assert.Equal(2, requiredCookies.Findings.Count(f => f.Code == "LEAST_PRIVILEGE_PERMISSION"
            && f.Severity == ManifestAuditSeverity.Warning));
    }

    [Fact]
    public void LiveRepoManifests_AreAuditedReadOnlyWithoutModification()
    {
        var root = FindRepoRoot();
        Assert.NotNull(root);

        // WP-M1 strict live regression: every shipped manifest must be clean.
        // The Chromium manifests are committed sources. extension-firefox/ is build
        // output (gitignored, `pwsh extension/build-firefox.ps1`), so its manifests
        // are audited whenever that generated tree exists - CI and the installer
        // regenerate it before this test runs.
        var hostFiles = new List<(string File, NativeHostTargetBrowser Target)>
        {
            (Path.Combine(root!, "extension", "com.gannet.host.json"), NativeHostTargetBrowser.Chromium)
        };
        var extensionManifests = new List<string>
        {
            Path.Combine(root!, "extension", "manifest.json")
        };
        var firefoxBuild = Path.Combine(root!, "extension-firefox");
        if (Directory.Exists(firefoxBuild))
        {
            hostFiles.Add((Path.Combine(firefoxBuild, "com.gannet.host.json"), NativeHostTargetBrowser.Firefox));
            extensionManifests.Add(Path.Combine(firefoxBuild, "manifest.json"));
        }
        foreach (var (file, target) in hostFiles)
        {
            Assert.True(File.Exists(file), $"missing host manifest: {file}");
            var before = File.GetLastWriteTimeUtc(file);
            var report = ExtensionAndHostManifestValidator.AuditNativeHostManifest(File.ReadAllText(file), target);
            Assert.Empty(report.Findings);
            Assert.Equal(before, File.GetLastWriteTimeUtc(file));
        }

        foreach (var file in extensionManifests)
        {
            Assert.True(File.Exists(file), $"missing extension manifest: {file}");
            var before = File.GetLastWriteTimeUtc(file);
            var length = new FileInfo(file).Length;
            var report = ExtensionAndHostManifestValidator.ValidateExtensionManifest(File.ReadAllText(file));
            Assert.Empty(report.Findings);
            Assert.Equal(before, File.GetLastWriteTimeUtc(file));
            Assert.Equal(length, new FileInfo(file).Length);
        }
    }

    private static string? FindRepoRoot()
    {
        var dir = new DirectoryInfo(AppContext.BaseDirectory);
        while (dir is not null)
        {
            if (File.Exists(Path.Combine(dir.FullName, "Gannet.sln"))) return dir.FullName;
            dir = dir.Parent;
        }
        return null;
    }
}
