using System.IO;

namespace ReaDM.Shell;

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
    // native-messaging convention. Firefox honours the same key on Windows.
    public string HostKeyPath =>
        "Software\\" + VendorPath + "\\NativeMessagingHosts\\" + BrowserIntegration.HostId;

    // Vendor component of the HKCU path ("Google\\Chrome", "Opera Software", ...).
    public string VendorPath { get; init; } = "";

    public bool Registered => BrowserIntegration.KeyIsManifest(HostKeyPath);

    public bool Installed => ExePath is { } p && File.Exists(p);

    // Windows needs the manifest to exist before the key is useful.
    public bool Ready => Registered && File.Exists(BrowserIntegration.ManifestPath);
}
