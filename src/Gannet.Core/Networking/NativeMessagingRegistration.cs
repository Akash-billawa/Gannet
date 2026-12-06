using System;
using System.Collections.Generic;
using System.IO;

namespace Gannet.Core.Networking;

public interface INativeMessagingRegistry
{
    string? GetDefaultValue(string keyPath);
    void SetDefaultValue(string keyPath, string value);
    bool KeyExists(string keyPath);
    void DeleteKeyTree(string keyPath);
}

public sealed record NativeMessagingTarget(
    string Id,
    string Name,
    string KeyPath,
    string ManifestPath,
    bool Installed,
    bool Enabled);

public sealed record NativeMessagingRegistrationResult(
    bool Success,
    string Diagnostic,
    IReadOnlyList<string> Registered,
    IReadOnlyList<string> Removed,
    IReadOnlyList<string> Failed);

public static class NativeMessagingRegistration
{
    public const string HostId = NativeMessagingHost.HostId;
    public static string ChromeKeyPath => @"Software\Google\Chrome\NativeMessagingHosts\" + HostId;
    public static string EdgeKeyPath => @"Software\Microsoft\Edge\NativeMessagingHosts\" + HostId;

    public static bool IsOwnedRegistration(string? defaultValue, string manifestPath)
    {
        if (string.IsNullOrWhiteSpace(defaultValue) || string.IsNullOrWhiteSpace(manifestPath))
            return false;

        return string.Equals(defaultValue, manifestPath, StringComparison.OrdinalIgnoreCase);
    }

    public static NativeMessagingRegistrationResult Apply(
        IEnumerable<NativeMessagingTarget> targets,
        INativeMessagingRegistry registry)
    {
        ArgumentNullException.ThrowIfNull(targets);
        ArgumentNullException.ThrowIfNull(registry);

        var registered = new List<string>();
        var removed = new List<string>();
        var failed = new List<string>();

        foreach (var target in targets)
        {
            if (target is null)
                continue;

            var label = string.IsNullOrWhiteSpace(target.Name) ? target.Id : target.Name;

            if (target.Enabled)
            {
                if (!target.Installed)
                    continue;

                if (string.IsNullOrWhiteSpace(target.KeyPath))
                {
                    failed.Add($"{label} (<missing-key>): ArgumentException");
                    continue;
                }

                if (string.IsNullOrWhiteSpace(target.ManifestPath) || !File.Exists(target.ManifestPath))
                {
                    failed.Add($"{label} ({target.KeyPath}): ManifestMissing");
                    continue;
                }

                try
                {
                    registry.SetDefaultValue(target.KeyPath, target.ManifestPath);
                    var actual = registry.GetDefaultValue(target.KeyPath);
                    if (string.Equals(actual, target.ManifestPath, StringComparison.OrdinalIgnoreCase))
                        registered.Add(label);
                    else
                        failed.Add($"{label} ({target.KeyPath}): VerificationMismatch");
                }
                catch (Exception ex)
                {
                    failed.Add($"{label} ({target.KeyPath}): {ex.GetType().Name}");
                }
            }
            else
            {
                RemoveOwnedTarget(target, label, registry, removed, failed);
            }
        }

        return BuildResult(registered, removed, failed);
    }

    public static NativeMessagingRegistrationResult RemoveOwned(
        IEnumerable<NativeMessagingTarget> targets,
        INativeMessagingRegistry registry)
    {
        ArgumentNullException.ThrowIfNull(targets);
        ArgumentNullException.ThrowIfNull(registry);

        var removed = new List<string>();
        var failed = new List<string>();

        foreach (var target in targets)
        {
            if (target is null)
                continue;

            var label = string.IsNullOrWhiteSpace(target.Name) ? target.Id : target.Name;
            RemoveOwnedTarget(target, label, registry, removed, failed);
        }

        return BuildResult(Array.Empty<string>(), removed, failed);
    }

    private static void RemoveOwnedTarget(
        NativeMessagingTarget target,
        string label,
        INativeMessagingRegistry registry,
        List<string> removed,
        List<string> failed)
    {
        if (string.IsNullOrWhiteSpace(target.KeyPath))
            return;

        try
        {
            if (!registry.KeyExists(target.KeyPath))
                return;

            var current = registry.GetDefaultValue(target.KeyPath);
            if (IsOwnedRegistration(current, target.ManifestPath))
            {
                registry.DeleteKeyTree(target.KeyPath);
                removed.Add(label);
            }
        }
        catch (Exception ex)
        {
            failed.Add($"{label} ({target.KeyPath}): {ex.GetType().Name}");
        }
    }

    private static NativeMessagingRegistrationResult BuildResult(
        IReadOnlyList<string> registered,
        IReadOnlyList<string> removed,
        IReadOnlyList<string> failed)
    {
        var success = failed.Count == 0;
        string diagnostic;
        if (!success)
            diagnostic = $"registration failed: {string.Join("; ", failed)}";
        else if (registered.Count > 0 && removed.Count > 0)
            diagnostic = $"registered {string.Join(", ", registered)}; removed {string.Join(", ", removed)}";
        else if (registered.Count > 0)
            diagnostic = $"registered {string.Join(", ", registered)}";
        else if (removed.Count > 0)
            diagnostic = $"removed {string.Join(", ", removed)}";
        else
            diagnostic = "no registration changes";

        return new NativeMessagingRegistrationResult(success, diagnostic, registered, removed, failed);
    }
}
