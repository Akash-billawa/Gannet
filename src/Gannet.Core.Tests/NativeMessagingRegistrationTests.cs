using System;
using System.Collections.Generic;
using System.IO;
using Gannet.Core.Networking;
using Xunit;

namespace Gannet.Core.Tests;

public sealed class NativeMessagingRegistrationTests : IDisposable
{
    private readonly string _root = Path.Combine(Path.GetTempPath(), "nm-reg-tests-" + Guid.NewGuid().ToString("N"));
    private readonly string _chromiumManifest;
    private readonly string _firefoxManifest;

    public NativeMessagingRegistrationTests()
    {
        Directory.CreateDirectory(_root);
        _chromiumManifest = Path.Combine(_root, NativeMessagingHost.ChromiumManifestFile);
        _firefoxManifest = Path.Combine(_root, NativeMessagingHost.FirefoxManifestFile);
        File.WriteAllText(_chromiumManifest, "{}");
        File.WriteAllText(_firefoxManifest, "{}");
    }

    public void Dispose()
    {
        try { Directory.Delete(_root, recursive: true); } catch { }
    }

    [Fact]
    public void ApplyRegistersEdgeAndChromeIdempotently()
    {
        var registry = new FakeRegistry();
        var targets = new[]
        {
            new NativeMessagingTarget("chrome", "Google Chrome", NativeMessagingRegistration.ChromeKeyPath,
                _chromiumManifest, Installed: true, Enabled: true),
            new NativeMessagingTarget("edge", "Microsoft Edge", NativeMessagingRegistration.EdgeKeyPath,
                _chromiumManifest, Installed: true, Enabled: true)
        };

        var first = NativeMessagingRegistration.Apply(targets, registry);
        Assert.True(first.Success);
        Assert.Empty(first.Failed);
        Assert.Equal(new[] { "Google Chrome", "Microsoft Edge" }, first.Registered);
        Assert.Equal(_chromiumManifest, registry.GetDefaultValue(NativeMessagingRegistration.ChromeKeyPath));
        Assert.Equal(_chromiumManifest, registry.GetDefaultValue(NativeMessagingRegistration.EdgeKeyPath));

        var second = NativeMessagingRegistration.Apply(targets, registry);
        Assert.True(second.Success);
        Assert.Equal(first.Registered, second.Registered);
        Assert.Equal(2, registry.Count);
        Assert.Equal(_chromiumManifest, registry.GetDefaultValue(NativeMessagingRegistration.EdgeKeyPath));
    }

    [Fact]
    public void ApplySkipsNotInstalledWithoutFailure()
    {
        var registry = new FakeRegistry();
        var targets = new[]
        {
            new NativeMessagingTarget("edge", "Microsoft Edge", NativeMessagingRegistration.EdgeKeyPath,
                _chromiumManifest, Installed: false, Enabled: true)
        };

        var result = NativeMessagingRegistration.Apply(targets, registry);
        Assert.True(result.Success);
        Assert.Empty(result.Registered);
        Assert.Empty(result.Failed);
        Assert.False(registry.KeyExists(NativeMessagingRegistration.EdgeKeyPath));
    }

    [Fact]
    public void DisabledTargetRemovalAndRemoveOwnedRespectOwnership()
    {
        var registry = new FakeRegistry();
        const string foreignManifest = @"C:\OtherApp\other.json";
        registry.SetDefaultValue(NativeMessagingRegistration.EdgeKeyPath, _chromiumManifest);
        registry.SetDefaultValue(NativeMessagingRegistration.ChromeKeyPath, foreignManifest);

        var targets = new[]
        {
            new NativeMessagingTarget("edge", "Microsoft Edge", NativeMessagingRegistration.EdgeKeyPath,
                _chromiumManifest, Installed: true, Enabled: false),
            new NativeMessagingTarget("chrome", "Google Chrome", NativeMessagingRegistration.ChromeKeyPath,
                _chromiumManifest, Installed: true, Enabled: false),
            new NativeMessagingTarget("firefox", "Mozilla Firefox", @"Software\Mozilla\NativeMessagingHosts\com.gannet.host",
                _firefoxManifest, Installed: true, Enabled: false)
        };

        var applyResult = NativeMessagingRegistration.Apply(targets, registry);
        Assert.True(applyResult.Success);
        Assert.Equal(new[] { "Microsoft Edge" }, applyResult.Removed);
        Assert.False(registry.KeyExists(NativeMessagingRegistration.EdgeKeyPath));
        Assert.Equal(foreignManifest, registry.GetDefaultValue(NativeMessagingRegistration.ChromeKeyPath));

        // Re-seed owned Edge key and verify RemoveOwned behaves identically.
        registry.SetDefaultValue(NativeMessagingRegistration.EdgeKeyPath, _chromiumManifest.ToUpperInvariant());
        var removeResult = NativeMessagingRegistration.RemoveOwned(targets, registry);
        Assert.True(removeResult.Success);
        Assert.Equal(new[] { "Microsoft Edge" }, removeResult.Removed);
        Assert.False(registry.KeyExists(NativeMessagingRegistration.EdgeKeyPath));
        Assert.Equal(foreignManifest, registry.GetDefaultValue(NativeMessagingRegistration.ChromeKeyPath));
    }

    [Fact]
    public void ApplyFailsSanitizedOnReadBackMismatchAndRegistryException()
    {
        var registry = new FakeRegistry
        {
            ThrowOnSet = key => key == NativeMessagingRegistration.ChromeKeyPath
                ? new UnauthorizedAccessException("sensitive-secret-detail")
                : null,
            ReturnOnGet = key => key == NativeMessagingRegistration.EdgeKeyPath
                ? @"C:\stale\wrong.json"
                : null
        };

        var targets = new[]
        {
            new NativeMessagingTarget("chrome", "Google Chrome", NativeMessagingRegistration.ChromeKeyPath,
                _chromiumManifest, Installed: true, Enabled: true),
            new NativeMessagingTarget("edge", "Microsoft Edge", NativeMessagingRegistration.EdgeKeyPath,
                _chromiumManifest, Installed: true, Enabled: true)
        };

        var result = NativeMessagingRegistration.Apply(targets, registry);
        Assert.False(result.Success);
        Assert.Equal(2, result.Failed.Count);
        Assert.Contains("Google Chrome", result.Failed[0]);
        Assert.Contains(NativeMessagingRegistration.ChromeKeyPath, result.Failed[0]);
        Assert.Contains(nameof(UnauthorizedAccessException), result.Failed[0]);
        Assert.DoesNotContain("sensitive-secret-detail", result.Failed[0]);
        Assert.Contains("Microsoft Edge", result.Failed[1]);
        Assert.Contains(NativeMessagingRegistration.EdgeKeyPath, result.Failed[1]);
    }

    [Fact]
    public void ApplyFailsWhenManifestFileIsMissing()
    {
        var registry = new FakeRegistry();
        var missingManifest = Path.Combine(_root, "missing.json");
        var targets = new[]
        {
            new NativeMessagingTarget("edge", "Microsoft Edge", NativeMessagingRegistration.EdgeKeyPath,
                missingManifest, Installed: true, Enabled: true)
        };

        var result = NativeMessagingRegistration.Apply(targets, registry);
        Assert.False(result.Success);
        Assert.Single(result.Failed);
        Assert.False(registry.KeyExists(NativeMessagingRegistration.EdgeKeyPath));
    }

    private sealed class FakeRegistry : INativeMessagingRegistry
    {
        private readonly Dictionary<string, string?> _store = new(StringComparer.OrdinalIgnoreCase);

        public Func<string, Exception?>? ThrowOnSet { get; init; }
        public Func<string, string?>? ReturnOnGet { get; init; }
        public int Count => _store.Count;

        public string? GetDefaultValue(string keyPath)
        {
            if (ReturnOnGet is not null)
            {
                var overrideVal = ReturnOnGet(keyPath);
                if (overrideVal is not null)
                    return overrideVal;
            }
            return _store.TryGetValue(keyPath, out var value) ? value : null;
        }

        public void SetDefaultValue(string keyPath, string value)
        {
            var ex = ThrowOnSet?.Invoke(keyPath);
            if (ex is not null)
                throw ex;
            _store[keyPath] = value;
        }

        public bool KeyExists(string keyPath) => _store.ContainsKey(keyPath);

        public void DeleteKeyTree(string keyPath) => _store.Remove(keyPath);
    }
}
