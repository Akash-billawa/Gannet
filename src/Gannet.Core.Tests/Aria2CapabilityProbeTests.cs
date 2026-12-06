using System.IO;
using System.Linq;
using System.Threading;
using Gannet.Core.Engine;
using Xunit;

namespace Gannet.Core.Tests;

// TASK 0.48 (Feature F7 / B5): unit pins for the one-time capability probe
// (spec page 6, 0Q-03): parse the bundled aria2c.exe output, cache by binary
// identity, invalidate on replacement, degrade safely on any failure.
public sealed class Aria2CapabilityProbeTests : IDisposable
{
    private readonly string _dir;

    public Aria2CapabilityProbeTests()
    {
        _dir = Path.Combine(Path.GetTempPath(), "gannet-probe-test-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(_dir);
    }

    public void Dispose()
    {
        try { Directory.Delete(_dir, recursive: true); } catch { }
    }

    // ---- Parser pins ------------------------------------------------------

    [Fact]
    public void ParseFileAllocationHelpOutput_ExtractsTokenList()
    {
        var stdout = """
        Usage: aria2c [OPTIONS] [URI | MAGNET | TORRENT_FILE | METALINK_FILE]...
        Printing options whose name includes 'file-allocation'.
        Options:
         --file-allocation=METHOD     Specify file allocation method.
                                      Possible Values: none, prealloc, trunc, falloc
                                      Default: prealloc
                                      Tags: #basic, #file
        """;

        var values = Aria2CapabilityProbe.ParseFileAllocationHelpOutput(stdout);

        Assert.Equal(new[] { "none", "prealloc", "trunc", "falloc" }, values);
    }

    [Fact]
    public void ParseFileAllocationHelpOutput_HandlesWrappedMinGWText()
    {
        var stdout = """
                                              'trunc' uses ftruncate() system call or
                                              platform-specific counterpart to truncate a file
                                              to a specified length.

                                              Possible Values: none, prealloc, trunc, falloc (or omitting
                                              falloc / trunc on builds compiled without fallocate
                                              SetFileInformationByHandle).
                                              Default: prealloc
        """;

        var values = Aria2CapabilityProbe.ParseFileAllocationHelpOutput(stdout);

        Assert.Equal(new[] { "none", "prealloc", "trunc", "falloc" }, values);
    }

    [Fact]
    public void ParseFileAllocationHelpOutput_EmptyAndMalformed_FallbackToSafeSet()
    {
        Assert.Equal(Aria2CapabilityProbe.SafeFallbackValues, Aria2CapabilityProbe.ParseFileAllocationHelpOutput(string.Empty));
        Assert.Equal(Aria2CapabilityProbe.SafeFallbackValues, Aria2CapabilityProbe.ParseFileAllocationHelpOutput(null));
        Assert.Equal(Aria2CapabilityProbe.SafeFallbackValues, Aria2CapabilityProbe.ParseFileAllocationHelpOutput("Possible Values: (nothing usable)"));
        Assert.Equal(Aria2CapabilityProbe.SafeFallbackValues, Aria2CapabilityProbe.ParseFileAllocationHelpOutput("no usable tokens here at all"));
    }

    [Fact]
    public void ParseFileAllocationHelpOutput_RecognizesPartialTokenLists()
    {
        var stdout = "Possible Values: none, prealloc (this build lacks trunc and falloc)\nDefault: prealloc\n";
        var values = Aria2CapabilityProbe.ParseFileAllocationHelpOutput(stdout);

        Assert.Equal(new[] { "none", "prealloc" }, values);
        Assert.DoesNotContain("falloc", values);
    }

    [Fact]
    public void ParseVersionOutput_ExtractsVersionAndEnabledFeatures()
    {
        var stdout = """
        aria2 version 1.37.0
        Copyright (C) 2006, 2019 Tatsuhiro Tsujikawa

        Enabled Features: Async DNS, BitTorrent, Firefox3 Cookie, GZip, HTTPS, Message Digest, Metalink, XML-RPC, SFTP
        Hash Algorithms: sha-1, sha-224, sha-256, sha-384, sha-512, md5
        """;

        var (version, features) = Aria2CapabilityProbe.ParseVersionOutput(stdout);

        Assert.Equal("1.37.0", version);
        Assert.Equal(9, features.Count);
        Assert.Contains("BitTorrent", features);
        Assert.Contains("Async DNS", features);
        Assert.Contains("XML-RPC", features);
    }

    [Fact]
    public void ParseVersionOutput_EmptyAndMalformed_ReturnsUnknownAndEmpty()
    {
        var (version1, features1) = Aria2CapabilityProbe.ParseVersionOutput(string.Empty);
        Assert.Equal("unknown", version1);
        Assert.Empty(features1);

        var (version2, features2) = Aria2CapabilityProbe.ParseVersionOutput(null);
        Assert.Equal("unknown", version2);
        Assert.Empty(features2);

        var (version3, features3) = Aria2CapabilityProbe.ParseVersionOutput("aria2 version \nEnabled Features:\n");
        Assert.Equal("unknown", version3);
        Assert.Empty(features3);
    }

    // ---- Fixture-binary probe ---------------------------------------------

    private string CopyBinToTemp(string suffix)
    {
        var src = FindBundledAria2();
        if (!File.Exists(src)) throw Xunit.Sdk.SkipException.ForSkip("Bundled aria2c.exe not present in this checkout (set GANNET_ARIA2_EXE or publish publish_out/aria2c.exe).");
        var dst = Path.Combine(_dir, "aria2c-" + suffix + ".exe");
        File.Copy(src, dst);
        return dst;
    }

    private static string FindBundledAria2()
    {
        var env = Environment.GetEnvironmentVariable("GANNET_ARIA2_EXE");
        if (!string.IsNullOrWhiteSpace(env) && File.Exists(env)) return env;
        for (var dir = new DirectoryInfo(AppContext.BaseDirectory); dir is not null; dir = dir.Parent)
        {
            var candidate = Path.Combine(dir.FullName, "publish_out", "aria2c.exe");
            if (File.Exists(candidate)) return candidate;
        }
        return Path.Combine(AppContext.BaseDirectory, "aria2c.exe");
    }

    [SkippableFact]
    public void ComputeBinaryKey_IsStableForSameBytes_ChangingBytesChangeKey()
    {
        var a = CopyBinToTemp("a");
        var b = CopyBinToTemp("b");

        var ka = Aria2CapabilityProbe.ComputeBinaryKey(a);
        var kb = Aria2CapabilityProbe.ComputeBinaryKey(b);
        Assert.Equal(ka.Sha256, kb.Sha256);
        Assert.Equal(ka.Length, kb.Length);

        // Flip one byte and the sha changes (length stays).
        var bytes = File.ReadAllBytes(a);
        bytes[0] ^= 0xFF;
        File.WriteAllBytes(a, bytes);
        var ka2 = Aria2CapabilityProbe.ComputeBinaryKey(a);
        Assert.NotEqual(ka.Sha256, ka2.Sha256);
    }

    [SkippableFact]
    public void Probe_RealBundledBinary_ProducesCapabilities()
    {
        var src = FindBundledAria2();
        if (!File.Exists(src)) throw Xunit.Sdk.SkipException.ForSkip("Bundled aria2c.exe not present in this checkout.");

        var cap = Aria2CapabilityProbe.Probe(src);

        Assert.NotEqual("unknown", cap.Version);
        Assert.Contains(cap.EnabledFeatures, f => string.Equals(f, "BitTorrent", StringComparison.OrdinalIgnoreCase));
        Assert.Contains("falloc", cap.SupportedFileAllocationValues);
        Assert.Contains("none", cap.SupportedFileAllocationValues);
        Assert.True(cap.SupportsFileAllocation("falloc"));
        Assert.True(cap.SupportsFileAllocation("FALLOC")); // case-insensitive
        Assert.False(cap.SupportsFileAllocation("no-such-method"));
    }

    [SkippableFact]
    public void ProbeOrLoadCached_RoundTripsAndInvalidatesOnBinaryChange()
    {
        var binary = CopyBinToTemp("probe");
        var profile = Path.Combine(_dir, "profile");
        Directory.CreateDirectory(profile);

        var (first, sourceFirst) = Aria2CapabilityProbe.ProbeOrLoadCached(binary, profile);
        Assert.Equal("probed", sourceFirst);

        // Second pass: cache hit, identical record.
        var (second, sourceSecond) = Aria2CapabilityProbe.ProbeOrLoadCached(binary, profile);
        Assert.Equal("cached", sourceSecond);
        Assert.Equal(first.BinarySha256, second.BinarySha256);
        Assert.Equal(first.Version, second.Version);
        Assert.Equal(first.EnabledFeatures, second.EnabledFeatures);
        Assert.Equal(first.SupportedFileAllocationValues, second.SupportedFileAllocationValues);

        // Replace the binary: cache must invalidate and re-probe. A corrupt
        // executable cannot run, so the one-time probe degrades to the SAFE
        // fallback instead of crashing - either way source must switch away
        // from "cached".
        // R-79-03 / P-80-06: a just-executed executable can be briefly locked
        // by Windows / Defender under parallel-suite load. The probe itself is
        // deterministic (20/20 clean isolated repro), so fix the TEST's assumption
        // of immediate write access with a bounded retry (category (a) fix).
        byte[]? bytes = null;
        for (var attempt = 0; attempt < 6 && bytes is null; attempt++)
        {
            try { bytes = File.ReadAllBytes(binary); }
            catch (IOException) when (attempt < 5) { Thread.Sleep(100 * (attempt + 1)); }
        }
        Assert.NotNull(bytes);
        bytes![0] ^= 0xFF;
        for (var attempt = 0; ; attempt++)
        {
            try { File.WriteAllBytes(binary, bytes); break; }
            catch (IOException) when (attempt < 5) { Thread.Sleep(100 * (attempt + 1)); }
        }
        var (third, sourceThird) = Aria2CapabilityProbe.ProbeOrLoadCached(binary, profile);
        Assert.NotEqual("cached", sourceThird);
        Assert.NotEqual(first.BinarySha256, third.BinarySha256);
    }

    [Fact]
    public void ProbeOrLoadCached_MissingBinary_SafeFallback_NeverThrows()
    {
        var profile = Path.Combine(_dir, "profile-missing");
        Directory.CreateDirectory(profile);

        var (cap, source) = Aria2CapabilityProbe.ProbeOrLoadCached(Path.Combine(_dir, "no-such-binary.exe"), profile);

        Assert.Equal("unknown", cap.Version);
        Assert.Equal(Aria2CapabilityProbe.SafeFallbackValues, cap.SupportedFileAllocationValues);
        Assert.DoesNotContain("falloc", cap.SupportedFileAllocationValues);
        Assert.False(cap.SupportsFileAllocation("falloc"));
        Assert.Empty(cap.EnabledFeatures);
    }
}

// Deterministic, fast unit tests for the capability presence checks used by
// the option builder and Settings dialog.
public sealed class Aria2EngineCapabilitiesRecordTests
{
    private static Aria2EngineCapabilities Make(IReadOnlyList<string> supported) =>
        new("probe-binary", "sha-not-used", 1, DateTime.MinValue, "1.37.0", new[] { "Async DNS" }, supported, DateTime.MinValue);

    [Fact]
    public void SupportsFileAllocation_IsCaseInsensitive()
    {
        var cap = Make(new[] { "none", "falloc" });

        Assert.True(cap.SupportsFileAllocation("falloc"));
        Assert.True(cap.SupportsFileAllocation("FALLOC"));
        Assert.True(cap.SupportsFileAllocation("Falloc"));
        Assert.False(cap.SupportsFileAllocation("trunc"));
    }
}
