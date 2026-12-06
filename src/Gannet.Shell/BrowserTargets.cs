using System.IO;

namespace Gannet.Shell;

// One browser the native-messaging host can be registered for. Built-in browsers
// are resolved from their standard install paths; a user-added browser keeps the
// executable path and the registry vendor key they picked, so the same file picker
// works for any Chromium fork or a portable build.
public sealed record BrowserTarget(
    string Id,
    string Name,
    string? ExePath,
    bool Chromium,
    bool IsCustom)
{
    // HKCU path that maps the host id to the manifest, per Microsoft's
    // native-messaging convention. Firefox honours the same layout on Windows
    // (Software\Mozilla\NativeMessagingHosts\com.gannet.host).
    public string HostKeyPath => ExtensionCapable
        ? "Software\\" + VendorPath + "\\NativeMessagingHosts\\" + BrowserIntegration.HostId
        : string.Empty;

    // Vendor component of the HKCU path ("Google\\Chrome", "Opera Software", ...).
    public string VendorPath { get; init; } = "";

    // Internet Explorer has no extension API at all - no Chromium engine and no
    // WebExtension host - so no native-messaging key can ever be written for it.
    // The row stays in the list as an informational fallback, never a toggle.
    public bool ExtensionCapable { get; init; } = true;

    public bool Registered => ExtensionCapable && File.Exists(ManifestPath) &&
                              BrowserIntegration.KeyIsManifest(HostKeyPath, ManifestPath);

    public bool Installed => ExePath is { } p && File.Exists(p);

    // Windows needs the manifest to exist before the key is useful.
    public bool Ready => Registered && File.Exists(ManifestPath);

    // Chromium browsers read allowed_origins, Firefox reads allowed_extensions;
    // both manifests point at the same Gannet.Host.exe in the same data directory.
    public string ManifestPath => Chromium
        ? BrowserIntegration.ChromiumManifestPath
        : BrowserIntegration.FirefoxManifestPath;
}
